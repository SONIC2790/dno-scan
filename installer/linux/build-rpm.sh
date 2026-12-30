#!/usr/bin/env bash
# Сборка RPM для Rosa Linux (mos12).
# Запускать на Linux с .NET SDK 8 и пакетом rpm-build, из любого места:
#   installer/linux/build-rpm.sh
# Результат: installer/Output/dno-scan-<версия>-3.x86_64.rpm
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
LINUX_DIR="$ROOT/installer/linux"
BUILD="$LINUX_DIR/build"
PUBLISH="$BUILD/publish"
# Дерево rpmbuild в каталоге без пробелов: rpm плохо переносит пробелы в путях сборки.
TOP="$(mktemp -d /tmp/dno-scan-rpmbuild.XXXXXXXX)"
trap 'rm -rf "$TOP"' EXIT
APP="$ROOT/src/DNO.Scan.App"
CORE_CSPROJ="$ROOT/src/DNO.Scan.Core/DNO.Scan.Core.csproj"

need() {
    command -v "$1" >/dev/null 2>&1 || { echo "Не найдено: $1 ($2)" >&2; exit 1; }
}
need dotnet "установите dotnet-sdk-8.0"
need rpmbuild "установите пакет rpm-build"
need strip "установите пакет binutils"
cd "$ROOT"

# Без этого пакета NAPS2.Images.Skia не заработает на Linux. Проверка заставляет добавить его до сборки.
if ! grep -q 'SkiaSharp.NativeAssets.Linux.NoDependencies' "$CORE_CSPROJ"; then
    echo "В DNO.Scan.Core.csproj нет SkiaSharp.NativeAssets.Linux." >&2
    echo "Добавьте <PackageReference Include=\"SkiaSharp.NativeAssets.Linux.NoDependencies\" Version=\"4.159.0\" /> и запустите снова." >&2
    exit 1
fi

rm -rf "$BUILD"
mkdir -p "$TOP"/BUILD "$TOP"/RPMS "$TOP"/SOURCES "$TOP"/SPECS "$TOP"/SRPMS "$PUBLISH"

echo "== Публикация linux-x64"
dotnet publish "$APP" -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=false \
    -o "$PUBLISH"

cp "$LINUX_DIR/dno-scan.desktop" "$TOP/SOURCES/"
cp "$LINUX_DIR/dno-scan.rpmlintrc" "$TOP/SOURCES/"

echo "== rpmbuild"
rpmbuild -bb \
    --define "_topdir $TOP" \
    --define "publishdir $PUBLISH" \
    --define "logodir $ROOT/installer" \
    "$LINUX_DIR/dno-scan.spec"

OUT="$ROOT/installer/Output"
mkdir -p "$OUT"
cp "$TOP"/RPMS/*/dno-scan-*.rpm "$OUT"/
echo "== Готово:"
ls -1 "$OUT"/dno-scan-*.rpm
