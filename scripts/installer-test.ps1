param([string]$Setup, [string]$FeedBad, [string]$FeedGood, [string]$BadSetup)
# Runs on the Windows VM: silent install, update refusal (bad signature), update success, silent uninstall.
$ErrorActionPreference = 'Continue'
$dest = "$env:LOCALAPPDATA\Programs\CopyVista"; $exe = "$dest\CopyVista.exe"
$lnk = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\CopyVista.lnk"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CopyVista'
$fail = 0
function Check($name, $ok, $detail) { if ($ok) { "PASS  $name  $detail" } else { $script:fail++; "FAIL  $name  $detail" } }
function Ver { if (Test-Path $exe) { (Get-Item $exe).VersionInfo.FileVersion } else { '(missing)' } }
function InSession($cmd, $tn) {
  schtasks /Create /TN $tn /TR "cmd /c $cmd" /SC ONCE /ST 00:00 /IT /F 2>&1 | Out-Null
  schtasks /Run /TN $tn 2>&1 | Out-Null
}
function Launch($feed) { Get-Process CopyVista -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
  Remove-Item "$env:APPDATA\CopyVista\update.log" -ErrorAction SilentlyContinue
  Set-Content C:\cv\inst\launch.cmd "set COPYVISTA_UPDATE_URL=$feed`r`nstart `"`" `"$exe`""
  InSession 'C:\cv\inst\launch.cmd' 'cv-launch' }
function WaitUntil($sec, [scriptblock]$cond) { $t = Get-Date; while (((Get-Date) - $t).TotalSeconds -lt $sec) { if (& $cond) { return $true }; Start-Sleep 2 }; return $false }
function Log { if (Test-Path "$env:APPDATA\CopyVista\update.log") { (Get-Content "$env:APPDATA\CopyVista\update.log") -join ' | ' } else { '(no log)' } }

# --- clean slate
Get-Process CopyVista -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
if (Test-Path "$dest\Uninstall.exe") { Start-Process "$dest\Uninstall.exe" '/S' -Wait; Start-Sleep 4 }

# --- 1. silent install
$p = Start-Process $Setup '/S' -Wait -PassThru
Check 'install: setup exits 0' ($p.ExitCode -eq 0) "exit $($p.ExitCode)"
Check 'install: exe in %LOCALAPPDATA%\Programs\CopyVista' (Test-Path $exe) $exe
Check 'install: version is 1.1.0' ((Ver) -like '1.1.0*') (Ver)
Check 'install: Start menu shortcut' (Test-Path $lnk) $lnk
$r = Get-ItemProperty $key -ErrorAction SilentlyContinue
Check 'install: Apps & features entry' ($r -and $r.DisplayName -eq 'CopyVista' -and $r.DisplayVersion -eq '1.1.0' -and $r.Publisher -eq 'GuruHat') "$($r.DisplayName) $($r.DisplayVersion) $($r.Publisher)"
Check 'install: uninstall strings and size' ($r.UninstallString -and $r.QuietUninstallString -and $r.EstimatedSize -gt 0) "size $($r.EstimatedSize) KB"
Check 'install: silent install does not start the app' (-not (Get-Process CopyVista -ErrorAction SilentlyContinue)) ''

# --- 2. update with an untrusted signature must be refused
$sig = Get-AuthenticodeSignature $BadSetup
Check 'update: the test installer carries a signature Windows does not trust' ($sig.Status -ne 'Valid' -and $sig.Status -ne 'NotSigned') "status $($sig.Status)"
Launch $FeedBad
Check 'update: app starts' (WaitUntil 30 { Get-Process CopyVista -ErrorAction SilentlyContinue }) ''
Start-Sleep 9; Set-Content C:\cv\inst\update.cmd "`"$exe`" --update"; InSession 'C:\cv\inst\update.cmd' 'cv-update'
$refused = WaitUntil 60 { (Log) -match 'Update failed' }
Check 'update: untrusted signature is refused' $refused (Log)
Check 'update: version stays 1.1.0 and the app keeps running' ((Ver) -like '1.1.0*' -and (Get-Process CopyVista -ErrorAction SilentlyContinue)) (Ver)

# --- 3. good update
Launch $FeedGood
Check 'update: app restarts' (WaitUntil 30 { Get-Process CopyVista -ErrorAction SilentlyContinue }) ''
Start-Sleep 9; Set-Content C:\cv\inst\update.cmd "`"$exe`" --update"; InSession 'C:\cv\inst\update.cmd' 'cv-update'
$done = WaitUntil 120 { (Ver) -like '9.9.9*' -and (Get-Process CopyVista -ErrorAction SilentlyContinue) }
Check 'update: installs 9.9.9 and starts it again' $done "version $(Ver); $(Log)"
$r = Get-ItemProperty $key -ErrorAction SilentlyContinue
Check 'update: Apps & features shows 9.9.9' ($r.DisplayVersion -eq '9.9.9') $r.DisplayVersion
Check 'update: shortcut and install folder intact' ((Test-Path $lnk) -and (Test-Path $exe)) ''

# --- 4. uninstall
Get-Process CopyVista -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name CopyVista -Value "`"$exe`" --login"
Start-Process "$dest\Uninstall.exe" '/S'
$gone = WaitUntil 40 { -not (Test-Path $exe) }
Check 'uninstall: exe removed' $gone ''
Start-Sleep 3
Check 'uninstall: shortcut removed' (-not (Test-Path $lnk)) ''
Check 'uninstall: Apps & features entry removed' (-not (Test-Path $key)) ''
Check 'uninstall: login item removed' ($null -eq (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name CopyVista -ErrorAction SilentlyContinue)) ''
Check 'uninstall: user settings kept on a silent uninstall' (Test-Path "$env:APPDATA\CopyVista") ''
"`n$(if ($fail) { "$fail FAILED" } else { 'ALL PASSED' })"
