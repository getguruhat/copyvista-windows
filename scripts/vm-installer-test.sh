#!/bin/bash
# Tests the installer, auto-update and uninstall on the VMware Windows VM, against a local fake release feed.
# Builds: 1.1.0 (unsigned, the "installed" version), 9.9.9 unsigned (the good update), 9.9.9 signed with a throwaway
# self-signed certificate (Windows does not trust it, so the updater must refuse it).
set -euo pipefail
cd "$(dirname "$0")/.."
NAME="${1:-Windows 11 ARM}"; USER_NAME="Andre"
VMRUN="/Applications/VMware Fusion.app/Contents/Public/vmrun"; VMX="$HOME/Virtual Machines.localized/$NAME.vmwarevm/$NAME.vmx"
W="${TMPDIR:-/tmp}/cv-installer-test"; rm -rf "$W"; mkdir -p "$W/good" "$W/bad" "$W/cert"

openssl req -x509 -newkey rsa:2048 -nodes -keyout "$W/cert/k.pem" -out "$W/cert/c.pem" -days 2 -subj "/CN=CopyVista Test (self-signed)/O=GuruHat Test" -addext "keyUsage=digitalSignature" -addext "extendedKeyUsage=codeSigning" 2>/dev/null
openssl pkcs12 -export -inkey "$W/cert/k.pem" -in "$W/cert/c.pem" -out "$W/cert/t.pfx" -passout pass:testpass 2>/dev/null
SIGN_PFX="$W/cert/t.pfx" SIGN_PASS=testpass SIGN_TS="" scripts/build-installer.sh 9.9.9 >/dev/null; cp dist/CopyVista-Setup-9.9.9.exe "$W/bad/"
scripts/build-installer.sh 9.9.9 >/dev/null; cp dist/CopyVista-Setup-9.9.9.exe "$W/good/"
scripts/build-installer.sh 1.1.0 | tail -2
IP="$("$VMRUN" -T fusion getGuestIPAddress "$VMX" -wait)"
HOST="$(ifconfig | awk -v ip="${IP%.*}." 'index($2, ip)==1 && $1=="inet" {print $2; exit}')"
echo "VM $IP, Mac $HOST"
python3 scripts/fake-release-server.py --dir "$W/srv-good" --installer "$W/good/CopyVista-Setup-9.9.9.exe" --host "$HOST" --port 8765 >/dev/null & P1=$!
python3 scripts/fake-release-server.py --dir "$W/srv-bad" --installer "$W/bad/CopyVista-Setup-9.9.9.exe" --host "$HOST" --port 8766 >/dev/null & P2=$!
trap 'kill $P1 $P2 2>/dev/null' EXIT; sleep 1
SSH=(ssh -o BatchMode=yes "$USER_NAME@$IP")
"${SSH[@]}" 'New-Item -ItemType Directory C:\cv\inst -Force | Out-Null'
scp -q dist/CopyVista-Setup-1.1.0.exe "$W/bad/CopyVista-Setup-9.9.9.exe" scripts/installer-test.ps1 "$USER_NAME@$IP:C:/cv/inst/"
"${SSH[@]}" "Rename-Item C:\\cv\\inst\\CopyVista-Setup-9.9.9.exe C:\\cv\\inst\\bad-9.9.9.exe -Force; powershell -NoProfile -ExecutionPolicy Bypass -File C:\\cv\\inst\\installer-test.ps1 -Setup C:\\cv\\inst\\CopyVista-Setup-1.1.0.exe -BadSetup C:\\cv\\inst\\bad-9.9.9.exe -FeedBad http://$HOST:8766/latest.json -FeedGood http://$HOST:8765/latest.json"
