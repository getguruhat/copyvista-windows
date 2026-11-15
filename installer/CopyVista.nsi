; CopyVista per-user installer. Build with:  makensis -DVERSION=1.2.3 -DEXE=path\to\CopyVista.exe -DOUT=path\to\Setup.exe installer/CopyVista.nsi
; No administrator rights needed: installs to %LOCALAPPDATA%\Programs\CopyVista, adds a Start menu shortcut and an
; Apps & features entry. Silent use:  Setup.exe /S   (add /UPDATE to start CopyVista afterwards, which is what auto-update does).
Unicode true
ManifestDPIAware true
RequestExecutionLevel user
SetCompressor /SOLID lzma

!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!ifndef EXE
  !define EXE "..\bin\Release\net48\CopyVista.exe"
!endif
!ifndef OUT
  !define OUT "..\dist\CopyVista-Setup-${VERSION}.exe"
!endif

!define APP "CopyVista"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\CopyVista"

Name "${APP}"
OutFile "${OUT}"
InstallDir "$LOCALAPPDATA\Programs\CopyVista"
InstallDirRegKey HKCU "Software\CopyVista" "InstallDir"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "CompanyName" "GuruHat"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "MIT licence"

!include MUI2.nsh
!include FileFunc.nsh
!include LogicLib.nsh

!define MUI_ICON "..\res\CopyVista.ico"
!define MUI_UNICON "..\res\CopyVista.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Install CopyVista"
!define MUI_WELCOMEPAGE_TEXT "Capture it. Mark it up. Find it later.$\r$\n$\r$\nThis installs CopyVista for your account only. No administrator rights are needed."
!define MUI_FINISHPAGE_RUN "$INSTDIR\CopyVista.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Start CopyVista"
!define MUI_FINISHPAGE_TEXT "Press Ctrl+Shift+2 any time to capture an area."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ; CopyVista needs .NET Framework 4.8 (built into Windows 10 May 2019 Update and later, and Windows 11).
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_OK|MB_ICONSTOP "CopyVista needs .NET Framework 4.8. Install it from https://dotnet.microsoft.com/download/dotnet-framework/net48 and run this setup again."
    Abort
  ${EndIf}
FunctionEnd

Section "Install"
  SetOutPath "$INSTDIR"
  ; A running copy would lock the exe (an update runs this while CopyVista is still closing).
  nsExec::Exec 'taskkill /F /IM CopyVista.exe'
  Sleep 800
  File "${EXE}"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateShortcut "$SMPROGRAMS\CopyVista.lnk" "$INSTDIR\CopyVista.exe" "" "$INSTDIR\CopyVista.exe" 0

  WriteRegStr HKCU "Software\CopyVista" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "CopyVista"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "GuruHat"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\CopyVista.exe"
  WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" "$0"

  ; Auto-update runs this silently with /UPDATE: bring CopyVista back afterwards.
  ${GetParameters} $R0
  ${GetOptions} $R0 "/UPDATE" $R1
  ${IfNot} ${Errors}
    Exec '"$INSTDIR\CopyVista.exe"'
  ${EndIf}
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /F /IM CopyVista.exe'
  Sleep 800
  Delete "$INSTDIR\CopyVista.exe"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\CopyVista.lnk"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "CopyVista"
  DeleteRegKey HKCU "${UNINST_KEY}"
  DeleteRegKey HKCU "Software\CopyVista"
  ; Settings and the screenshot index stay unless you say otherwise. Your screenshots are never touched.
  IfSilent +3
  MessageBox MB_YESNO|MB_ICONQUESTION "Also delete CopyVista's settings and screenshot index?$\r$\n(Your screenshots stay where they are.)" IDNO +2
  RMDir /r "$APPDATA\CopyVista"
SectionEnd
