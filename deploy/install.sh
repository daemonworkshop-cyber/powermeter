#!/usr/bin/env bash
# Установка systemd-юнита на устройстве. Запускать на Raspberry Pi под пользователем с sudo.
# Ожидает, что приложение уже скопировано в /opt/powermeter.

set -euo pipefail

SERVICE_NAME="powermeter"
UNIT_SOURCE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/powermeter.service"
APP_DIR="/opt/powermeter"

if [ ! -x "$APP_DIR/PowerMeter.Host" ]; then
    echo "Не найден $APP_DIR/PowerMeter.Host. Сначала скопируйте сборку из deploy/publish.sh." >&2
    exit 1
fi

if ! id powermeter >/dev/null 2>&1; then
    echo "Создаю пользователя powermeter"
    sudo useradd --system --home-dir "$APP_DIR" --shell /usr/sbin/nologin powermeter
fi

sudo usermod -aG i2c,gpio,spi,dialout powermeter
sudo chown -R powermeter:powermeter "$APP_DIR"

# Шина I2C на штатных физических пинах 3/5 (BCM2/BCM3, i2c1). Драйвер
# измерителя сюда больше не посягает: его disable и board2 перенесены на
# физ. 29/31 (BCM5/BCM6).
NEEDS_REBOOT=0
CONFIG_FILE=""
for candidate in /boot/firmware/config.txt /boot/config.txt; do
    if [ -f "$candidate" ]; then
        CONFIG_FILE="$candidate"
        break
    fi
done

if [ -n "$CONFIG_FILE" ]; then
    # Включаем ОБЕ шины, чтобы раскладка (поле Layout в настройках) менялась
    # без правки config.txt и без перезагрузки:
    #   i2c_arm = I2C1 на физ. 3/5   — раскладка I2c1;
    #   i2c_vc  = I2C0 на физ. 27/28 — раскладка I2c0 (на этом ядре это /dev/i2c-11).
    for param in i2c_arm i2c_vc; do
        if grep -qE "^[[:space:]]*dtparam=${param}=on" "$CONFIG_FILE"; then
            echo "$param уже включён в $CONFIG_FILE"
        else
            echo "Включаю $param в $CONFIG_FILE"
            echo "dtparam=${param}=on" | sudo tee -a "$CONFIG_FILE" >/dev/null
            NEEDS_REBOOT=1
        fi
    done
else
    echo "Не найден config.txt — включите I2C вручную (raspi-config)." >&2
fi

# Нативный модуль cs5463 из npm вызывает wiringPiSetupPhys (физическая
# нумерация), а драйвер рассчитан на классическую wiringPi. Пока модуль не
# пересобран из исправленного исходника, каналы не переключаются, а board1
# занимает SDA и ломает I2C. Пересобираем, если исходник есть в пакете.
NATIVE_SRC="$APP_DIR/PiPowerMeter-master/native-src/cs5463/CS5463.cc"
MODULE_DIR="$APP_DIR/PiPowerMeter-master/node_modules/cs5463"
BUILD_SCRIPT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/build-cs5463-module.sh"

if [ -f "$NATIVE_SRC" ] && [ -d "$MODULE_DIR" ] && [ -f "$BUILD_SCRIPT" ]; then
    echo "Пересобираю нативный модуль cs5463 (правильная нумерация пинов)"
    if sudo bash "$BUILD_SCRIPT" "$APP_DIR/PiPowerMeter-master"; then
        echo "Модуль cs5463 пересобран"
    else
        echo "ВНИМАНИЕ: не удалось пересобрать модуль cs5463." >&2
        echo "  Каналы не будут переключаться. Запустите вручную:" >&2
        echo "  sudo bash $BUILD_SCRIPT $APP_DIR/PiPowerMeter-master" >&2
    fi
elif [ -d "$MODULE_DIR" ]; then
    echo "ВНИМАНИЕ: модуль cs5463 есть, но исходник native-src не найден." >&2
    echo "  Если каналы не переключаются — пересоберите модуль вручную." >&2
fi

sudo cp "$UNIT_SOURCE" "/etc/systemd/system/$SERVICE_NAME.service"
sudo systemctl daemon-reload
sudo systemctl enable --now "$SERVICE_NAME"
echo
sudo systemctl --no-pager --full status "$SERVICE_NAME" || true
echo
echo "Логи: journalctl -u $SERVICE_NAME -f"

if [ "$NEEDS_REBOOT" -eq 1 ]; then
    echo
    echo "ТРЕБУЕТСЯ ПЕРЕЗАГРУЗКА: включён i2c_vc, до неё шина на пинах 27/28 недоступна."
    echo "После перезагрузки проверьте: i2cdetect -l | grep i2c_vc"
fi
