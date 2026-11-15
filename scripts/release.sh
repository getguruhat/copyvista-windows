#!/bin/bash
# Publishes a release that the in-app updater can see: builds (and signs, if SIGN_PFX is set) the installer, then creates a GitHub
# release v<version> with CopyVista-Setup-<version>.exe and SHA256SUMS.txt.
# The updater reads https://api.github.com/repos/getguruhat/copyvista-windows/releases/latest without credentials, so the
# release must be publicly readable for installed copies to find it (a private repo returns 404 to them).
# Usage: scripts/release.sh 1.2.0 ["release notes"]
set -euo pipefail
cd "$(dirname "$0")/.."
V="${1:?usage: release.sh <version> [notes]}"; NOTES="${2:-CopyVista $V}"
scripts/build-installer.sh "$V"
gh release create "v$V" "dist/CopyVista-Setup-$V.exe" dist/SHA256SUMS.txt --title "CopyVista $V" --notes "$NOTES"
