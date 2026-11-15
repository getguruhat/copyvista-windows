#!/bin/bash
# Authenticode-signs a Windows exe with osslsigncode (brew install osslsigncode), in place.
# Needs a code-signing certificate you own: SIGN_PFX=path/to/cert.pfx SIGN_PASS=... scripts/sign.sh file.exe
# Optional: SIGN_TS (RFC 3161 timestamp server, default DigiCert's) so signatures outlive the certificate.
set -euo pipefail
FILE="$1"; : "${SIGN_PFX:?set SIGN_PFX to your .pfx}"; : "${SIGN_PASS:?set SIGN_PASS}"
TS="${SIGN_TS-http://timestamp.digicert.com}"
ARGS=(-pkcs12 "$SIGN_PFX" -pass "$SIGN_PASS" -n "CopyVista" -i "https://github.com/getguruhat" -h sha256)
[ -n "$TS" ] && ARGS+=(-ts "$TS")
osslsigncode sign "${ARGS[@]}" -in "$FILE" -out "$FILE.signed" >/dev/null
mv "$FILE.signed" "$FILE"
osslsigncode verify -in "$FILE" 2>&1 | grep -E "Signature verification|Subject" | head -3 || true
