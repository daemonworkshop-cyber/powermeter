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

sudo cp "$UNIT_SOURCE" "/etc/systemd/system/$SERVICE_NAME.service"
sudo systemctl daemon-reload
sudo systemctl enable --now "$SERVICE_NAME"

echo
sudo systemctl --no-pager --full status "$SERVICE_NAME" || true
echo
echo "Логи: journalctl -u $SERVICE_NAME -f"
