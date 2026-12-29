# CopyVista for Windows, .NET Framework 4.8

The same app as the earlier Electron version (kept under the `electron-v1` tag), rewritten for **.NET Framework 4.8**: one **~5 MB exe**, no runtime to ship (4.8 is part of Windows 10 and 11), and a per-user installer with auto-update.

**Capture it. Mark it up. Find it later.** Press **Ctrl+Shift+2**, drag over anything, draw on it, then copy or save. Windows' built-in text recognition names the file and picks its folder.

**[Download for Windows 10 and 11](https://github.com/getguruhat/copyvista-windows/releases/latest)** · [Website](https://guruhat.com/apps/copyvista/?ref=github) · [Mac version](https://github.com/getguruhat/copyvista-macos)

Free and open source. The installer isn't signed yet, so if Windows SmartScreen warns you, click **More info**, then **Run anyway**.

![Marking up a capture](docs/capture.png)

![Magnifying a detail and pixelating an email address](docs/private.png)

![Settings for Claude Code, Codex and other MCP apps](docs/ai-tools.png)

## Features

- Capture overlay on every display, with selection handles, rectangle, ellipse, arrow, line, pen, marker, text, **magnifier** and **pixelate**, eight colours, stroke sizes (wheel or `[` `]`), Shift constraints, **aspect ratios** (1:1, 4:5, 3:4, 9:16, 16:9), Copy / Save / Undo / Esc.
- Tray panel with Capture Area, recent screenshots and the two quick switches; Settings with General, Saving, Toolbar, AI Tools and About; light, dark or system; launch at login; per-monitor DPI.
- **MCP server**, built in: `CopyVista.exe --mcp` speaks MCP over stdio with `search_screenshots`, `get_screenshot`, `latest_screenshot`, `list_windows`, `capture_window` (presets, redaction, menus), `list_presets`, `save_preset`, `delete_preset`, `request_screenshot`. No helper script needed.
- **Copy text** reads the text in the selection with Windows OCR, puts it on the clipboard and shows how many words it copied. It stays open and says "No text found" if there is none.
- **Cut out** removes the background around the main subject with the [u2netp](https://github.com/xuebinqin/U-2-Net) model (Apache-2.0, 4.6 MB, embedded in the exe). It runs through **Windows ML**, which is part of Windows 10 1809+ and 11, so no extra DLLs. Press Cut out again, or Undo, to bring the background back. Save and Copy keep the transparency.

```bat
claude mcp add --scope user copyvista -- "C:\Path\To\CopyVista.exe" --mcp
```

Settings → AI Tools has the command with the right path to copy.

## Install, update, uninstall

- **Install:** run `CopyVista-Setup-x.y.z.exe`. It installs for your account only (no administrator rights) to `%LOCALAPPDATA%\Programs\CopyVista`, adds a Start menu shortcut and an Apps & features entry, and checks that .NET Framework 4.8 is present. Silent: `Setup.exe /S`.
- **Update:** CopyVista checks GitHub releases when it starts and every few hours (switch in Settings → General). When there is a newer one the panel says so; one click downloads the installer, checks its **SHA-256** against the `SHA256SUMS.txt` published with the release, checks its **Authenticode signature** (unsigned is accepted only when the checksum matches; a signature Windows does not trust is refused), runs it silently and starts the new version. Settings → About has **Check for updates**. Every step is logged in `%APPDATA%\CopyVista\update.log`.
- **Uninstall:** Apps & features, or `Uninstall.exe`. Settings and the screenshot index are kept unless you say otherwise; your screenshots are never touched.

### Releasing (for maintainers)

```sh
scripts/build-installer.sh 1.2.0          # dist/CopyVista-Setup-1.2.0.exe + SHA256SUMS.txt (needs: brew install makensis)
scripts/release.sh 1.2.0 "what changed"   # builds, then creates the GitHub release with both files
```

The updater reads `api.github.com/repos/getguruhat/copyvista-windows/releases/latest` without credentials, so the release has to be publicly readable (a private repo returns 404 to installed copies).

**Code signing.** `scripts/sign.sh` signs with `osslsigncode` (`brew install osslsigncode`) using a certificate you own: set `SIGN_PFX` and `SIGN_PASS` and `build-installer.sh` signs both the exe and the installer, with a timestamp. Without a certificate trusted by Windows, SmartScreen warns on first run; a self-signed certificate does not help with that (the updater correctly refuses one). An EV or OV code-signing certificate from a certificate authority is what removes the warning.

## How it is built

Plain WinForms with custom-drawn UI, GDI+ for images, P/Invoke for windows and capture, `System.Web.Extensions` for JSON. No NuGet packages at run time. OCR calls `Windows.Media.Ocr` and Cut out calls `Windows.AI.MachineLearning`, both through small embedded PowerShell scripts (extracted to `%APPDATA%\CopyVista`). Cut out takes about 1 to 4 seconds on CPU.

```sh
dotnet build -c Release          # builds on macOS or Windows; output in bin/Release/net48/CopyVista.exe
./vm-test.sh                     # build, copy to the VMware Windows VM, run --selftest
./vm-test.sh --e2e               # same, but drive the real overlay on the VM desktop
scripts/vm-installer-test.sh     # install, update (good and untrusted-signature), uninstall, against a local fake release feed
```

`CopyVista.exe --selftest <dir>` and `--e2e <dir>` write `results.json` and PNGs of what they rendered.
