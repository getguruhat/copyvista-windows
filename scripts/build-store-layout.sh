#!/bin/bash
# Builds out/msix-layout: the folder makeappx packs into the Microsoft Store package
# (makeappx pack /d out/msix-layout /p CopyVista-<version>.msix).
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' CopyVista.csproj | head -1)"
rm -rf bin/Release obj out/msix-layout; mkdir -p out/msix-layout
dotnet build -c Release 2>&1 | grep -E "error|Build succeeded"
cp bin/Release/net48/CopyVista.exe out/msix-layout/
cp -R msix/Assets out/msix-layout/
sed "s/Version=\"0\.0\.0\.0\"/Version=\"$VERSION.0\"/" msix/AppxManifest.xml > out/msix-layout/AppxManifest.xml
xmllint --noout out/msix-layout/AppxManifest.xml
echo "Layout ready: out/msix-layout (version $VERSION.0)"
