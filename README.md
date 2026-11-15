# CopyVista for Windows, .NET Framework 4.8

The same app as the earlier Electron version (kept under the `electron-v1` tag), rewritten for **.NET Framework 4.8**: one **~5 MB exe**, no runtime to ship (4.8 is part of Windows 10 and 11), no installer needed.

**Capture it. Mark it up. Find it later.** Press **Ctrl+Shift+2**, drag over anything, draw on it, then copy or save. Windows' built-in text recognition names the file and picks its folder.

## Features

- Capture overlay on every display, with selection handles, rectangle, ellipse, arrow, line, pen, marker, text, **magnifier** and **pixelate**, eight colours, stroke sizes (wheel or `[` `]`), Shift constraints, **aspect ratios** (1:1, 4:5, 3:4, 9:16, 16:9), Copy / Save / Undo / Esc.
- Tray panel with Capture Area, recent screenshots and the two quick switches; Settings with General, Saving, Toolbar, AI Tools and About; light, dark or system; launch at login; per-monitor DPI.
- **MCP server**, built in: `CopyVista.exe --mcp` speaks MCP over stdio with `search_screenshots`, `get_screenshot`, `latest_screenshot`, `list_windows`, `capture_window` (presets, redaction, menus), `list_presets`, `save_preset`, `delete_preset`, `request_screenshot`. No helper script needed.
- **Cut out** removes the background around the main subject with the [u2netp](https://github.com/xuebinqin/U-2-Net) model (Apache-2.0, 4.6 MB, embedded in the exe). It runs through **Windows ML**, which is part of Windows 10 1809+ and 11, so no extra DLLs. Press Cut out again, or Undo, to bring the background back. Save and Copy keep the transparency.

```bat
claude mcp add --scope user copyvista -- "C:\Path\To\CopyVista.exe" --mcp
```

Settings → AI Tools has the command with the right path to copy.

## How it is built

Plain WinForms with custom-drawn UI, GDI+ for images, P/Invoke for windows and capture, `System.Web.Extensions` for JSON. No NuGet packages at run time. OCR calls `Windows.Media.Ocr` and Cut out calls `Windows.AI.MachineLearning`, both through small embedded PowerShell scripts (extracted to `%APPDATA%\CopyVista`). Cut out takes about 1 to 4 seconds on CPU.

```sh
dotnet build -c Release          # builds on macOS or Windows; output in bin/Release/net48/CopyVista.exe
./vm-test.sh                     # build, copy to the VMware Windows VM, run --selftest
./vm-test.sh --e2e               # same, but drive the real overlay on the VM desktop
```

`CopyVista.exe --selftest <dir>` and `--e2e <dir>` write `results.json` and PNGs of what they rendered.
