#!/usr/bin/env bash
# Публикация self-contained сборки под Raspberry Pi (linux-arm64).
# Использование: ./deploy/publish.sh [каталог-вывода]

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="${1:-$ROOT/artifacts/linux-arm64}"

rm -rf "$OUT"
mkdir -p "$OUT"

dotnet publish "$ROOT/src/PowerMeter.Host/PowerMeter.Host.csproj" \
    --configuration Release \
    --runtime linux-arm64 \
    --self-contained true \
    --output "$OUT" \
    --nologo

if [ -d "$ROOT/PiPowerMeter-master" ]; then
    echo
    echo "JS-обёртки драйверов уже лежат в $OUT/PiPowerMeter-master."
    echo "На Pi нужны нативные модули CS5490 и cs5463 — скопируйте каталог целиком"
    echo "(в нём должен быть node_modules):"
    echo "  rsync -a --exclude .git '$ROOT/PiPowerMeter-master/' pi@raspberry:/opt/powermeter/PiPowerMeter-master/"
    echo "Проверка на устройстве: node -e \"require('/opt/powermeter/PiPowerMeter-master/CS5490')\""
fi

echo
echo "Готово: $OUT"
echo "Перенос: rsync -a '$OUT/' pi@raspberry:/opt/powermeter/"
