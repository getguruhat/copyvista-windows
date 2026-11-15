#!/bin/bash
# Builds CopyVista for Windows ARM64, copies it into the VMware Fusion Windows VM (see Windows11-ARM-VM-Kit) and runs
# the self-test (or, with --e2e, the interactive end-to-end run on the VM's real desktop). Results land in ./out/vm.
# Every run uses a fresh folder in the VM, so nothing stale or locked from an earlier run can leak in.
# Usage: scripts/vm-test.sh [--e2e] ["VM name"]
set -euo pipefail
cd "$(dirname "$0")/.."
FLAG="--selftest"; [ "${1:-}" = "--e2e" ] && { FLAG="--e2e"; shift; }
NAME="${1:-Windows 11 ARM}"; USER_NAME="Andre"
VMRUN="/Applications/VMware Fusion.app/Contents/Public/vmrun"
VMX="$HOME/Virtual Machines.localized/$NAME.vmwarevm/$NAME.vmx"
RUN="run$(date +%s)"; D="C:\\cv\\$RUN"

npm run pack -- arm64 >/dev/null
rm -f dist/CopyVista-arm64.zip && (cd dist && zip -qr CopyVista-arm64.zip CopyVista-win32-arm64)

IP="$("$VMRUN" -T fusion getGuestIPAddress "$VMX" -wait)"
SSH=(ssh -o BatchMode=yes -o StrictHostKeyChecking=accept-new "$USER_NAME@$IP")
echo "VM at $IP, run folder $D"
"${SSH[@]}" "Get-Process CopyVista,notepad -ErrorAction SilentlyContinue | Stop-Process -Force; New-Item -ItemType Directory $D\\out -Force | Out-Null"
scp -q dist/CopyVista-arm64.zip "$USER_NAME@$IP:C:/cv/$RUN/CopyVista.zip"
"${SSH[@]}" "Expand-Archive $D\\CopyVista.zip $D -Force"

# GUI runs must happen in the logged-in desktop session, so a one-shot scheduled task bound to it (/IT) starts them.
"${SSH[@]}" "Set-Content $D\\run.cmd \"set APPDATA=$D\\appdata\`r\`n$D\\CopyVista-win32-arm64\\CopyVista.exe $FLAG $D\\out > $D\\out\\log.txt 2>&1\"
  schtasks /Create /TN cv-run /TR \"cmd /c $D\\run.cmd\" /SC ONCE /ST 00:00 /IT /RL HIGHEST /F | Out-Null; schtasks /Run /TN cv-run | Out-Null"
echo "Running $FLAG on the VM desktop..."
RESULT="results.json"; [ "$FLAG" = "--e2e" ] && RESULT="results-e2e.json"
for i in $(seq 1 120); do
  sleep 5
  if "${SSH[@]}" "Test-Path $D\\out\\$RESULT" | grep -q True; then break; fi
done
mkdir -p out && rm -rf out/vm
"$VMRUN" -T fusion captureScreen "$VMX" out/desktop.png 2>/dev/null || true
scp -q -r "$USER_NAME@$IP:C:/cv/$RUN/out" out/vm
[ -f out/desktop.png ] && mv out/desktop.png out/vm/desktop-after.png
tail -60 out/vm/log.txt
