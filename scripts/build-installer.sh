#!/bin/bash
# Builds dist/CopyVista-Setup-<version>.exe and dist/SHA256SUMS.txt.
# Usage: scripts/build-installer.sh [version]
# If SIGN_PFX (and SIGN_PASS) are set, CopyVista.exe and the setup are signed with scripts/sign.sh.
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
VERSION="${1:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' CopyVista.csproj | head -1)}"
rm -rf bin/Release obj; mkdir -p dist
dotnet build -c Release -p:Version="$VERSION" 2>&1 | grep -E "error|Build succeeded"
EXE="bin/Release/net48/CopyVista.exe"
[ -n "${SIGN_PFX:-}" ] && scripts/sign.sh "$EXE"
OUT="dist/CopyVista-Setup-$VERSION.exe"
LC_ALL=en_US.UTF-8 makensis -V2 -DVERSION="$VERSION" -DEXE="../$EXE" -DOUT="../$OUT" installer/CopyVista.nsi
[ -n "${SIGN_PFX:-}" ] && scripts/sign.sh "$OUT"
(cd dist && shasum -a 256 "CopyVista-Setup-$VERSION.exe" > SHA256SUMS.txt)
echo "Built $OUT ($(du -h "$OUT" | cut -f1))"; cat dist/SHA256SUMS.txt
