#!/usr/bin/env bash
# Сборка нативного модуля cs5463 для Node.js на Raspberry Pi.
#
# Зачем это нужно:
#   Пакет cs5463 из npm собирается из исходника, который вызывает
#   wiringPiSetupPhys() — ФИЗИЧЕСКУЮ нумерацию пинов. Драйвер же
#   PiPowerMeter (cs5463.js) написан под классическую нумерацию wiringPi
#   (channel0=0 -> BCM17 и т.д.). Из-за рассинхрона адрес каналов уходил
#   на чужие линии (BCM7/10/9/14), мультиплексор не переключался, а
#   board1=8 занимал BCM2 (SDA) и убивал шину I2C.
#
#   Здесь модуль собирается из локального исправленного исходника
#   (PiPowerMeter-master/native/cs5463/CS5463.cc), где вызывается
#   wiringPiSetup() — классическая нумерация. С ней карта драйвера верна.
#
# Использование (на Raspberry Pi):
#   sudo bash deploy/build-cs5463-module.sh [каталог_драйверов]
# По умолчанию: /opt/powermeter/PiPowerMeter-master
set -euo pipefail

DRIVER_ROOT="${1:-/opt/powermeter/PiPowerMeter-master}"
SRC_DIR="$DRIVER_ROOT/native-src/cs5463"
MODULE_DIR="$DRIVER_ROOT/node_modules/cs5463"

step() { printf '\n=== %s\n' "$*"; }
fail() { printf 'ОШИБКА: %s\n' "$*" >&2; exit 1; }

step "1. Проверки"
[ -d "$DRIVER_ROOT" ] || fail "нет каталога драйверов $DRIVER_ROOT"
command -v node >/dev/null || fail "не найден node"
command -v gcc >/dev/null || fail "не найден gcc (apt install build-essential)"
[ -d "$MODULE_DIR" ] || fail "нет $MODULE_DIR — сначала npm install"

if ! ls /usr/lib/libwiringPi.so /usr/local/lib/libwiringPi.so >/dev/null 2>&1; then
    fail "не найдена libwiringPi — установите wiringPi"
fi
echo "node: $(node --version)"
echo "Модуль: $MODULE_DIR"

step "2. Копирование исправленного исходника"
[ -f "$SRC_DIR/CS5463.cc" ] || fail "нет $SRC_DIR/CS5463.cc в пакете"
cp "$SRC_DIR/CS5463.cc" "$MODULE_DIR/CS5463.cc"
cp "$SRC_DIR/binding.gyp" "$MODULE_DIR/binding.gyp"

# binding.gyp из репозитория иногда приходит с BOM — gyp такое не читает
sed -i '1s/^\xEF\xBB\xBF//' "$MODULE_DIR/binding.gyp" 2>/dev/null || true
sed -i '1s/^\xEF\xBB\xBF//' "$MODULE_DIR/CS5463.cc" 2>/dev/null || true

if ! grep -q 'wiringPiSetup ()' "$MODULE_DIR/CS5463.cc"; then
    fail "в исходнике нет wiringPiSetup() — проверьте SRC_DIR/CS5463.cc"
fi
echo "ok  исходник содержит wiringPiSetup() (классическая нумерация)"

step "3. Сборка модуля"
cd "$MODULE_DIR"
if [ -x "$DRIVER_ROOT/node_modules/.bin/node-gyp" ]; then
    GYP="$DRIVER_ROOT/node_modules/.bin/node-gyp"
elif command -v node-gyp >/dev/null; then
    GYP="$(command -v node-gyp)"
else
    fail "не найден node-gyp (npm install node-gyp -g)"
fi
echo "node-gyp: $GYP"

"$GYP" rebuild --nodedir=/usr 2>&1 | tail -20

step "4. Проверка загрузки"
cat > /tmp/_chk_cs5463.js <<'EOF'
try {
    const m = require('/opt/powermeter/PiPowerMeter-master/node_modules/cs5463');
    console.log('cs5463 загружается: OK');
} catch (e) {
    console.log('cs5463 ОШИБКА: ' + e.message);
    process.exit(1);
}
EOF
node /tmp/_chk_cs5463.js; rm -f /tmp/_chk_cs5463.js

step "5. Что линкуется"
ldd "$MODULE_DIR/build/Release/cs5463.node" | grep -i wiring || true
strings "$MODULE_DIR/build/Release/cs5463.node" | grep -m1 'wiringPiSetup' || true

cat <<'TXT'

Готово. Дальше:
  sudo systemctl restart powermeter
  curl -s http://127.0.0.1:8080/api/health

Ожидается state=Ready, samplesWritten растёт, каналы переключаются.
TXT
