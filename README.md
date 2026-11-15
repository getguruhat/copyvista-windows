# CopyVista for Windows

**Capture it. Mark it up. Find it later.**

CopyVista for Windows is the Windows version of GuruHat's [macOS screenshot tool](../macos). Press **Ctrl+Shift+2**, drag over anything, draw on it, then copy or save. When you save, Windows' built-in text recognition reads the screenshot and the file gets a descriptive name and a category folder, such as `Finance\Acme invoice 4821.png`.

Built with Electron. No accounts, cloud service, analytics, or network calls except an optional update check. Everything, including the naming, happens on your PC.

## Features (same as the Mac app)

- Lightshot-style capture: drag to select, then move or resize with the handles. Works across several displays and any DPI scaling.
- Rectangle, ellipse, arrow, line, pen, marker, text, **magnifier** (1.5x to 6x) and **pixelate** (hides passwords or faces). Eight colours, strokes from 1 to 16 (scroll wheel or `[` `]`). Hold **Shift** for squares, circles and 45° lines.
- **Aspect ratios** for social posts: 1:1, 4:5, 3:4, 9:16, 16:9. Scroll to resize a locked selection.
- **Cut out** removes a plain background around the subject so you can copy or save a transparent PNG.
- **Copy** (Ctrl+C), **Save** (Ctrl+S), **Undo** (Ctrl+Z), **Esc** to close.
- Tray panel with Capture Area, recent screenshots, and the two quick switches; Settings with General, Saving, Toolbar, AI Tools and About; light, dark or system; launch at login.
- Your toolbar, your way: Settings → Toolbar has a checkmark for every tool and action.
- **MCP server** for Claude Code, Codex and other AI tools: `search_screenshots`, `get_screenshot`, `latest_screenshot`, `list_windows`, `capture_window` (presets, redaction, menus), `list_presets`, `save_preset`, `delete_preset`, `request_screenshot`. Same tools, same options, same permission questions as the Mac app.

## How it differs from macOS

| macOS | Windows |
| --- | --- |
| ⌘⇧2 | Ctrl+Shift+2 |
| Apple Vision OCR | `Windows.Media.Ocr` (needs an OCR language, English is built in) |
| Apple Intelligence names the file | A text heuristic picks the most telling line of text, plus keyword and app rules for the category. Windows has no on-device language model to call. |
| Vision "lift subject" for Cut out | Edge flood-fill: removes the dominant background colour connected to the selection's edges. Good for plain backgrounds, says "No subject found" otherwise. |
| ScreenCaptureKit window capture | `PrintWindow` (works when partly covered); `include_menus` captures the screen region instead |
| Screen Recording permission | Not needed on Windows |
| Pixel scale 1 to 3 = display points | Size multiplier 1 to 3 of the window's own pixels |

## Use

1. Press **Ctrl+Shift+2**, or click the tray icon and choose **Capture Area**.
2. Drag over an area, mark it up, and click **Save** or **Copy**.

Screenshots go to `Pictures\CopyVista` by default. Change the folder in Settings.

## Use from Claude Code or Codex (MCP)

In Settings → AI Tools use **Copy for Claude Code** (or **Copy for Codex**) and paste the command in a terminal. It looks like:

```bat
claude mcp add --scope user copyvista -- cmd /c "C:\Apps\CopyVista-win32-arm64\copyvista-mcp.cmd"
```

`copyvista-mcp.cmd` starts `CopyVista.exe` in Node mode, because Electron's normal mode cannot read stdin on Windows. The MCP server reads the screenshot index without the app running, and starts the app when an AI tool asks for a screenshot or a window.

Data lives in `%APPDATA%\CopyVista` (`prefs.json`, `index.json`, `presets.json`).

## Build and test

```sh
npm install
npm start                  # run from source
npm run icon               # rebuild assets/CopyVista.ico
npm run pack               # dist/CopyVista-win32-arm64 and -x64 (works from macOS or Linux). Only ARM64 has been tested so far.
scripts/vm-test.sh         # pack, copy into the VMware Fusion Windows VM, run --selftest
scripts/vm-test.sh --e2e   # same, but drive the real capture overlay on the VM desktop with synthetic input
```

Checks that need no input:

```bat
CopyVista.exe --selftest out   :: logic, OCR, redaction, presets, window capture, MCP protocol, UI renders
CopyVista.exe --e2e out        :: overlay, every tool, save, copy, cancel, and the AI-tool request flow
```

Both write `results.json` and PNGs of what they rendered.

MIT licensed.
