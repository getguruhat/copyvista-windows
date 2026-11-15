'use strict';
const path = require('path');
const fs = require('fs');
const {
  app, BrowserWindow, Tray, Menu, nativeImage, nativeTheme, globalShortcut, screen, desktopCapturer,
  clipboard, ClipboardItem, ipcMain, dialog, shell,
} = require('electron');

app.setName('CopyVista');
const prefs = require('./prefs');
app.setPath('userData', path.join(prefs.dataDir, 'electron'));

const MCP_MODE = process.argv.includes('--mcp');

if (MCP_MODE) {
  // `CopyVista.exe --mcp` is the MCP server for Claude Code, Codex and other clients, not the app.
  // Electron's GUI-subsystem exe cannot read stdin, so the MCP server runs as plain Node: use copyvista-mcp.cmd.
  console.error('Run the MCP server with copyvista-mcp.cmd (it starts this exe in Node mode).');
  app.exit(2);
} else {
  startApp();
}

function startApp() {
  const ocr = require('./ocr');
  const namer = require('./namer');
  const saver = require('./saver');
  const index = require('./index');
  const presets = require('./presets');
  const redactor = require('./redactor');
  const requests = require('./requests');
  const imaging = require('./imaging');
  const winCap = require('./windows');
  const updates = require('./updates');

  const HOTKEY = 'CommandOrControl+Shift+2';
  const HOTKEY_TEXT = 'Ctrl ⇧ 2';
  const PRELOAD = path.join(__dirname, 'preload.js');
  const R = (f) => path.join(__dirname, '..', 'renderer', f);
  const ICON = path.join(__dirname, '..', '..', 'assets', 'CopyVistaIcon.png');
  const argv = process.argv;
  const launchedAtLogin = argv.includes('--login');
  const SELFTEST = argv.includes('--selftest') || argv.includes('--e2e') || argv.includes('--render');

  if (!SELFTEST && !app.requestSingleInstanceLock()) { app.quit(); return; }

  let tray = null, panel = null, settings = null, toast = null;
  let overlays = [];
  let capturing = false;
  let session = null; // { appName, wins }
  let pendingRequest = null; // { id, reason }
  let ocrStatus = { ok: true, text: 'Checking Windows text recognition…' };
  let update = null;
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

  app.on('window-all-closed', () => {}); // a tray app stays alive with no windows
  app.on('second-instance', (_e, args) => {
    if (args.includes('--capture')) startCapture(); else showPanel();
  });

  // ------------------------------------------------------------ state shared with the panel and Settings

  function buildState() {
    const all = prefs.read();
    return {
      prefs: { ...all, saveFolder: prefs.get('saveFolder') },
      folderDisplay: prefs.folderDisplay(),
      recents: prefs.recents(),
      ocr: ocrStatus,
      update,
      hotkeyText: HOTKEY_TEXT,
      version: app.getVersion(),
      launchAtLogin: app.getLoginItemSettings().openAtLogin,
      toolbarItems: prefs.TOOLBAR_ITEMS,
      exePath: path.join(path.dirname(process.execPath), 'copyvista-mcp.cmd'),
    };
  }

  function pushState() {
    const s = buildState();
    for (const w of [panel, settings]) if (w && !w.isDestroyed()) w.webContents.send('state', s);
  }
  prefs.events.on('change', pushState);

  function applyAppearance() {
    nativeTheme.themeSource = prefs.get('appearance') || 'system';
  }

  // ------------------------------------------------------------ toast

  function showToast(text, { symbol = 'checkCircle', autoHide = 2800 } = {}) {
    if (!toast || toast.isDestroyed()) {
      toast = new BrowserWindow({
        width: 560, height: 60, show: false, frame: false, transparent: true, resizable: false, skipTaskbar: true, focusable: false,
        alwaysOnTop: true, hasShadow: false, webPreferences: { preload: PRELOAD },
      });
      toast.setIgnoreMouseEvents(true);
      toast.setAlwaysOnTop(true, 'screen-saver');
      toast.loadFile(R('toast.html'));
      toast.webContents.once('did-finish-load', () => toast.__ready = true);
      toast.on('closed', () => { toast = null; });
    }
    const go = () => {
      const d = screen.getDisplayNearestPoint(screen.getCursorScreenPoint());
      const w = 560;
      toast.setBounds({ x: Math.round(d.workArea.x + d.workArea.width / 2 - w / 2), y: d.workArea.y + 18, width: w, height: 60 });
      toast.webContents.send('toast:show', { text, symbol, autoHide });
      toast.showInactive();
      clearTimeout(toast.__hide);
      if (autoHide) toast.__hide = setTimeout(() => { if (toast && !toast.isDestroyed()) toast.hide(); }, autoHide + 600);
    };
    if (toast.__ready) go(); else toast.webContents.once('did-finish-load', go);
  }
  ipcMain.on('toast:height', () => {});

  // ------------------------------------------------------------ panel (the tray popup)

  function createPanel() {
    panel = new BrowserWindow({
      width: 384, height: 320, show: false, frame: false, transparent: true, resizable: false, skipTaskbar: true,
      alwaysOnTop: true, hasShadow: false, fullscreenable: false, webPreferences: { preload: PRELOAD },
    });
    panel.setAlwaysOnTop(true, 'pop-up-menu');
    panel.loadFile(R('panel.html'));
    panel.on('blur', () => { if (!panel.webContents.isDevToolsOpened()) panel.hide(); });
    panel.on('closed', () => { panel = null; });
  }

  function placePanel() {
    const b = panel.getBounds();
    const trayBounds = tray && !tray.isDestroyed() ? tray.getBounds() : null;
    const point = trayBounds && trayBounds.width ? { x: trayBounds.x + trayBounds.width / 2, y: trayBounds.y } : screen.getCursorScreenPoint();
    const d = screen.getDisplayNearestPoint(point);
    const wa = d.workArea;
    let x = trayBounds && trayBounds.width ? point.x - b.width / 2 : wa.x + wa.width - b.width - 4;
    x = Math.min(Math.max(x, wa.x + 4), wa.x + wa.width - b.width - 4);
    const taskbarOnTop = trayBounds && trayBounds.width && trayBounds.y < wa.y + wa.height / 2;
    const y = taskbarOnTop ? wa.y + 4 : wa.y + wa.height - b.height - 4;
    panel.setPosition(Math.round(x), Math.round(y));
  }

  function showPanel() {
    if (!panel || panel.isDestroyed()) createPanel();
    const go = () => { pushState(); placePanel(); panel.show(); panel.focus(); };
    if (panel.webContents.isLoading()) panel.webContents.once('did-finish-load', go); else go();
  }
  const hidePanel = () => { if (panel && !panel.isDestroyed()) panel.hide(); };
  const togglePanel = () => (panel && !panel.isDestroyed() && panel.isVisible() ? hidePanel() : showPanel());

  ipcMain.on('panel:height', (_e, height) => {
    if (!panel || panel.isDestroyed()) return;
    const b = panel.getBounds();
    const h = Math.max(120, Math.ceil(height));
    if (h === b.height) return;
    // Keep the edge nearest the taskbar where it is.
    const d = screen.getDisplayNearestPoint({ x: b.x, y: b.y });
    const bottomAnchored = b.y + b.height > d.workArea.y + d.workArea.height / 2;
    panel.setBounds({ x: b.x, y: bottomAnchored ? b.y + b.height - h : b.y, width: b.width, height: h });
  });

  // ------------------------------------------------------------ settings window

  function showSettings(tab) {
    if (settings && !settings.isDestroyed()) {
      settings.show(); settings.focus();
      if (tab) settings.webContents.send('settings:tab', tab);
      return;
    }
    settings = new BrowserWindow({
      width: 450, height: 560, useContentSize: true, title: 'CopyVista Settings', icon: ICON, resizable: false, maximizable: false,
      minimizable: false, fullscreenable: false, autoHideMenuBar: true, show: false,
      backgroundColor: nativeTheme.shouldUseDarkColors ? '#141416' : '#f3f4f7', webPreferences: { preload: PRELOAD },
    });
    settings.setMenuBarVisibility(false);
    settings.loadFile(R('settings.html'));
    settings.once('ready-to-show', () => { settings.center(); settings.show(); });
    settings.on('closed', () => { settings = null; });
    if (tab) settings.webContents.once('did-finish-load', () => settings.webContents.send('settings:tab', tab));
  }
  ipcMain.on('settings:height', (_e, h) => {
    if (!settings || settings.isDestroyed()) return;
    const [w] = settings.getContentSize();
    settings.setContentSize(w, Math.ceil(h));
  });

  // ------------------------------------------------------------ prefs and actions from the renderers

  const PREF_KEYS = new Set(['sortByCategory', 'useAI', 'copyOnSave', 'showMenuBarIcon', 'mcpEnabled', 'windowCaptureEnabled',
    'alwaysAllowedApps', 'hiddenToolbarItems', 'appearance']);

  ipcMain.handle('state', () => buildState());

  ipcMain.handle('pref', (_e, key, value) => {
    if (key === 'launchAtLogin') {
      app.setLoginItemSettings({ openAtLogin: !!value, path: process.execPath, args: app.isPackaged ? ['--login'] : [app.getAppPath(), '--login'] });
      pushState();
      return;
    }
    if (!PREF_KEYS.has(key)) return;
    prefs.set(key, value);
    if (key === 'appearance') applyAppearance();
    if (key === 'showMenuBarIcon') syncTray();
  });
  ipcMain.on('overlay:aspect', (_e, id) => prefs.set('aspectRatio', id));

  ipcMain.handle('action', async (_e, name, arg) => {
    switch (name) {
      case 'capture': hidePanel(); setTimeout(() => startCapture(), 250); break; // let the panel close before the screen is grabbed
      case 'settings': hidePanel(); showSettings(); break;
      case 'quit': app.quit(); break;
      case 'hidePanel': hidePanel(); break;
      case 'openFolder': fs.mkdirSync(prefs.get('saveFolder'), { recursive: true }); shell.openPath(prefs.get('saveFolder')); break;
      case 'showFile': if (typeof arg === 'string') shell.showItemInFolder(arg); break;
      case 'chooseFolder': {
        const r = await dialog.showOpenDialog(settings || undefined, { properties: ['openDirectory', 'createDirectory'], defaultPath: prefs.get('saveFolder'), buttonLabel: 'Choose' });
        if (!r.canceled && r.filePaths[0]) prefs.set('saveFolder', r.filePaths[0]);
        break;
      }
      case 'showAllTools': prefs.set('hiddenToolbarItems', []); break;
      case 'copyText': if (typeof arg === 'string') clipboard.writeText(arg); break;
      case 'openExternal': if (typeof arg === 'string' && /^https:\/\//.test(arg)) shell.openExternal(arg); break;
      case 'openUpdate': if (update) shell.openExternal(update.page); break;
    }
  });

  // ------------------------------------------------------------ tray

  function trayImage() {
    // The CopyVista glyph, drawn once from the app icon, 16 and 32 px.
    const img = nativeImage.createFromPath(ICON);
    return img.resize({ width: 32, height: 32, quality: 'best' });
  }

  function syncTray() {
    if (prefs.get('showMenuBarIcon') && !tray) {
      tray = new Tray(trayImage());
      tray.setToolTip(`CopyVista — ${HOTKEY_TEXT}`);
      tray.on('click', togglePanel);
      tray.on('right-click', () => {
        tray.popUpContextMenu(Menu.buildFromTemplate([
          { label: 'Capture Area', click: () => startCapture() },
          { label: 'Settings…', click: () => showSettings() },
          { type: 'separator' },
          { label: 'Quit CopyVista', click: () => app.quit() },
        ]));
      });
    } else if (!prefs.get('showMenuBarIcon') && tray) {
      hidePanel();
      tray.destroy(); tray = null;
    }
  }

  // ------------------------------------------------------------ capture session

  async function grabAll() {
    const displays = screen.getAllDisplays();
    const px = displays.map((d) => ({ w: Math.round(d.size.width * d.scaleFactor), h: Math.round(d.size.height * d.scaleFactor) }));
    const sources = await desktopCapturer.getSources({
      types: ['screen'], thumbnailSize: { width: Math.max(...px.map((p) => p.w)), height: Math.max(...px.map((p) => p.h)) },
    });
    return displays.map((d, i) => {
      const src = sources.find((s) => s.display_id === String(d.id)) || sources[i];
      return src && !src.thumbnail.isEmpty() ? { display: d, image: src.thumbnail } : null;
    }).filter(Boolean);
  }

  function failPending(message) {
    if (!pendingRequest) return;
    const { id } = pendingRequest;
    pendingRequest = null;
    requests.writeResponse(id, { status: 'error', message });
  }

  async function startCapture(hint) {
    if (session || capturing) return;
    capturing = true;
    hidePanel();
    try {
      await sleep(80);
      const [shots, fg] = await Promise.all([grabAll(), winCap.foreground().catch(() => null)]);
      if (!shots.length) { failPending('No screen could be captured.'); return; }
      const appName = fg && String(fg.process).toLowerCase() !== 'copyvista' ? fg.app : null;
      session = { appName, done: false };
      overlays = [];
      let ready = 0;
      for (const { display, image } of shots) {
        const b = display.bounds;
        const win = new BrowserWindow({
          x: b.x, y: b.y, width: b.width, height: b.height, frame: false, show: false, skipTaskbar: true, alwaysOnTop: true,
          resizable: false, movable: false, minimizable: false, maximizable: false, fullscreenable: false, hasShadow: false,
          backgroundColor: '#000000', enableLargerThanScreen: true, webPreferences: { preload: PRELOAD, backgroundThrottling: false },
        });
        win.setAlwaysOnTop(true, 'screen-saver');
        win.setBounds(b);
        win.loadFile(R('overlay.html'));
        const dataUrl = 'data:image/png;base64,' + image.toPNG().toString('base64');
        win.webContents.once('did-finish-load', () => {
          win.webContents.send('overlay:init', {
            image: dataUrl, cssWidth: b.width, cssHeight: b.height, hidden: prefs.get('hiddenToolbarItems'),
            aspect: prefs.get('aspectRatio'), hint,
          });
        });
        win.webContents.on('ipc-message', (e, channel, payload) => {
          if (channel === 'overlay:ready') {
            ready++;
            win.show();
            if (ready === 1 || win.getBounds().x === screen.getDisplayNearestPoint(screen.getCursorScreenPoint()).bounds.x) win.focus();
          } else if (channel === 'overlay:began') {
            overlays.forEach((o) => { if (o !== win && !o.isDestroyed()) o.webContents.send('overlay:reset'); });
          } else if (channel === 'overlay:done') {
            closeOverlays();
            finish(payload || { action: 'cancel' });
          }
        });
        overlays.push(win);
      }
    } catch (e) {
      closeOverlays();
      failPending(`Couldn't capture the screen: ${e.message}`);
      showToast(`Couldn't capture the screen: ${e.message}`, { symbol: 'warning' });
    } finally {
      capturing = false;
    }
  }

  function closeOverlays() {
    for (const o of overlays) if (!o.isDestroyed()) o.destroy();
    overlays = [];
  }

  async function finish({ action, annotated, clean }) {
    const appName = session && session.appName;
    session = null;
    const request = pendingRequest;
    pendingRequest = null;
    if (action === 'cancel' || !annotated || !clean) {
      if (request) requests.writeResponse(request.id, { status: 'cancelled' });
      return;
    }
    const png = Buffer.from(annotated, 'base64');
    if (action === 'copy') {
      await writeClipboardImage(png);
      if (!request) { showToast('Copied to clipboard'); return; }
    }
    if (action === 'save' && prefs.get('copyOnSave')) await writeClipboardImage(png);
    const useAI = prefs.get('useAI');
    showToast(useAI ? 'Reading your screenshot…' : 'Saving…', { symbol: 'sparkles', autoHide: 0 });
    try {
      const reading = await ocr.recognize(Buffer.from(clean, 'base64'));
      const text = ocr.textOf(reading);
      const info = useAI ? namer.analyze({ text, appName }) : { name: saver.timestampName(), category: '' };
      const file = saver.write(png, info.name, useAI ? info.category : null);
      const { width, height } = pngSize(png);
      const parent = path.dirname(file);
      const category = path.resolve(parent).toLowerCase() === path.resolve(prefs.get('saveFolder')).toLowerCase() ? '' : path.basename(parent);
      const entry = index.add({ filePath: file, name: path.basename(file, '.png'), category, app: appName, width, height, text, labels: [] });
      prefs.addRecent(file);
      showToast(`Saved  ·  ${path.basename(file)}`);
      if (request) requests.writeResponse(request.id, { status: 'saved', entry: entry.id });
    } catch (e) {
      showToast(`Couldn't save: ${e.message}`, { symbol: 'warning' });
      if (request) requests.writeResponse(request.id, { status: 'error', message: e.message });
    }
  }

  /** Electron 45's clipboard is the async W3C-style API: images go in as a PNG blob. */
  async function writeClipboardImage(png) {
    await clipboard.write([new ClipboardItem({ 'image/png': new Blob([png], { type: 'image/png' }) })]);
  }

  function pngSize(buf) { return { width: buf.readUInt32BE(16), height: buf.readUInt32BE(20) }; }

  // ------------------------------------------------------------ AI tool requests (MCP)

  const handled = new Set();

  async function handleRequest(id) {
    const request = requests.readRequest(id);
    if (!request) return;
    if (!prefs.get('mcpEnabled')) {
      return requests.writeResponse(id, { status: 'error', message: 'Access is off. Turn on "Let AI tools see my screenshots" in CopyVista Settings.' });
    }
    const kind = request.kind || 'screenshot';
    if (kind !== 'screenshot') return serveWindowRequest(id, kind, request);
    if (pendingRequest || session || capturing) return requests.writeResponse(id, { status: 'busy' });
    const reason = request.reason || '';
    pendingRequest = { id, reason };
    const ask = reason ? `An AI tool asks: ${reason}` : 'An AI tool asks for a screenshot';
    startCapture(`${ask}  ·  select an area, then Save or Copy  ·  Esc to cancel`);
  }

  /** The ask-before-capture dialog: Allow once, Always allow, Deny. */
  async function askPermission(appName, title) {
    const what = title ? `the “${title}” window in ${appName}` : `a window in ${appName}`;
    const r = await dialog.showMessageBox({
      type: 'question', title: 'CopyVista', message: `Let an AI tool capture ${appName}?`,
      detail: `An AI tool is asking CopyVista for a clean screenshot of ${what}. The image is saved in your CopyVista folder and sent to that tool.`,
      buttons: ['Allow once', `Always allow ${appName}`, 'Deny'], defaultId: 0, cancelId: 2, noLink: true, icon: nativeImage.createFromPath(ICON),
    });
    return ['once', 'always', 'deny'][r.response];
  }

  async function serveWindowRequest(id, kind, original) {
    const respond = (o) => requests.writeResponse(id, o);
    const request = { ...original };
    const preset = presets.apply(original.preset, request);
    if (!prefs.get('windowCaptureEnabled')) {
      return respond({ status: 'error', message: 'Window capture is off. Turn on "Let AI tools capture app windows" in CopyVista Settings → AI Tools.' });
    }
    try {
      const windows = await winCap.list();
      const allowed = prefs.get('alwaysAllowedApps');
      if (kind === 'list_windows') return respond({ status: 'ok', windows: winCap.describe(windows, allowed) });

      const win = winCap.pick(windows, { app: request.app, title: request.title, id: request.window_id });
      if (!win) return respond({ status: 'error', message: "No matching window. Use list_windows to see what is open, and make sure the app's window isn't minimized." });
      const key = String(win.process).toLowerCase();
      if (!allowed.map((a) => a.toLowerCase()).includes(key)) {
        const decision = await askPermission(win.app, win.title);
        if (decision === 'deny') return respond({ status: 'denied', message: "The user said no. Don't ask again unless they ask you to." });
        if (decision === 'always') prefs.set('alwaysAllowedApps', [...allowed, win.process]);
        if (!requests.requestExists(id)) return; // the tool gave up while the question was open
      }
      if (request.bring_to_front) {
        await bringToFront(win.id);
        await sleep(600);
      }
      if (!win.visible && !request.bring_to_front) {
        return respond({ status: 'error', message: "That window isn't visible (minimized or on another desktop). Ask the user to show it, or call again with bring_to_front." });
      }
      if (Number(request.delay) > 0) await sleep(Math.min(10, Number(request.delay)) * 1000);
      const shot = await winCap.capture(win, {
        shadow: request.shadow === true, scale: request.scale, background: request.background, padding: request.padding, includeMenus: request.include_menus === true,
      });
      let png = shot.png;
      let redaction = null;
      const kinds = redactor.kindsFrom(request.redact);
      const literals = Array.isArray(request.redact_text) ? request.redact_text.filter((s) => typeof s === 'string') : [];
      if (kinds.length || literals.length) {
        redaction = await redactor.redact(png, { kinds, literals }, {
          recognize: async (bytes) => ocr.recognize(await imaging.flattenOnWhite(bytes)),
          paint: (bytes, boxes) => imaging.paintBoxes(bytes, boxes),
        });
        png = redaction.png;
      }
      const reading = await ocr.recognize(await imaging.flattenOnWhite(png));
      // A window title can hold the very thing being redacted, so it stays out of the file name.
      const title = redaction ? '' : win.title || '';
      const name = request.name || (title ? `${win.app} ${title}` : `${win.app} window`);
      const file = saver.write(png, name, 'App windows');
      const parent = path.dirname(file);
      const category = path.resolve(parent).toLowerCase() === path.resolve(prefs.get('saveFolder')).toLowerCase() ? '' : path.basename(parent);
      const size = pngSize(png);
      const entry = index.add({ filePath: file, name: path.basename(file, '.png'), category, app: win.app, width: size.width, height: size.height, text: ocr.textOf(reading), labels: [] });
      prefs.addRecent(file);
      const hidden = redaction ? redaction.total : 0;
      showToast(`Captured ${win.app}${hidden ? `  ·  ${hidden} hidden` : ''}  ·  ${path.basename(file)}`);
      const details = { windows_in_picture: shot.included };
      if (preset) details.preset = preset.name;
      if (request.include_menus === true && shot.included === 1) {
        details.menus_note = 'No open menu or popover was found. Open it first (it closes if the app loses focus) and capture again.';
      }
      if (redaction) { details.redacted = redaction.counts; details.redaction_remaining = redaction.remaining; }
      respond({ status: 'saved', entry: entry.id, window: { app: win.app, title: win.title || '' }, capture: details });
    } catch (e) {
      respond({ status: 'error', message: e.message });
    }
  }

  async function bringToFront(hwnd) {
    const script = `Add-Type -Namespace N -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h,int c); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr h);'; [N.U]::ShowWindow([IntPtr]${hwnd},9) | Out-Null; [N.U]::SetForegroundWindow([IntPtr]${hwnd}) | Out-Null`;
    await new Promise((res) => require('child_process').execFile('powershell.exe', ['-NoProfile', '-Command', script], { windowsHide: true }, () => res()));
  }

  function pollRequests() {
    for (const id of requests.pending()) {
      if (handled.has(id)) continue;
      handled.add(id);
      handleRequest(id).catch((e) => requests.writeResponse(id, { status: 'error', message: e.message }));
    }
  }

  // ------------------------------------------------------------ start up

  app.whenReady().then(async () => {
    applyAppearance();
    Menu.setApplicationMenu(null);
    fs.mkdirSync(prefs.dataDir, { recursive: true });
    const serveRequests = () => {
      fs.writeFileSync(requests.pidFile, String(process.pid));
      fs.mkdirSync(requests.folder, { recursive: true });
      try { fs.watch(requests.folder, () => pollRequests()); } catch { /* polling below still works */ }
      setInterval(pollRequests, 700);
      pollRequests();
    };
    syncTray();

    if (SELFTEST) {
      const test = require('./selftest');
      return test.run({
        argv, showPanel, showSettings, startCapture, finish, serveRequests, applyAppearance, pushState,
        getPanel: () => panel, getSettings: () => settings, getOverlays: () => overlays, buildState, showToast,
      });
    }

    const ok = globalShortcut.register(HOTKEY, () => startCapture());
    if (!ok) showToast(`${HOTKEY_TEXT} is already used by another app. Capture from the tray panel instead.`, { symbol: 'warning', autoHide: 6000 });
    serveRequests();

    ocr.status().then((s) => { ocrStatus = s; pushState(); });
    updates.check(app.getVersion()).then((u) => { update = u; pushState(); });
    setInterval(() => updates.check(app.getVersion()).then((u) => { update = u; pushState(); }), 6 * 3600 * 1000);

    // With the tray icon off, opening the app is how you reach the panel. A launch at login stays quiet.
    if (!prefs.get('showMenuBarIcon') && !launchedAtLogin) setTimeout(showPanel, 400);
    if (argv.includes('--show-settings')) showSettings();
    if (argv.includes('--show-menu')) setTimeout(showPanel, 500);
    if (argv.includes('--capture')) setTimeout(() => startCapture(), 400);
  });

  app.on('will-quit', () => {
    globalShortcut.unregisterAll();
    try { if (!SELFTEST && Number(fs.readFileSync(requests.pidFile, 'utf8')) === process.pid) fs.rmSync(requests.pidFile, { force: true }); } catch { /* ignore */ }
  });
}
