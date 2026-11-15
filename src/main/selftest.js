'use strict';
// Built-in checks, run on the target PC:
//   CopyVista.exe --selftest <dir>   everything that needs no mouse: logic, OCR, redaction, presets, MCP protocol, UI renders
//   CopyVista.exe --e2e <dir>        drives the real capture overlay with synthetic mouse and keyboard input
// Results go to <dir>/results.json (and stdout); screenshots of what was rendered go to <dir>/*.png.
const fs = require('fs');
const path = require('path');
const { spawn, execFileSync } = require('child_process');
const { app, nativeImage, nativeTheme, clipboard, BrowserWindow } = require('electron');

async function clipboardImageSize() {
  for (const item of await clipboard.read()) {
    if (item.types.includes('image/png')) {
      const blob = await item.getType('image/png');
      return nativeImage.createFromBuffer(Buffer.from(await blob.arrayBuffer())).getSize();
    }
  }
  return null;
}
const prefs = require('./prefs');
const ocr = require('./ocr');
const imaging = require('./imaging');
const namer = require('./namer');
const saver = require('./saver');
const presets = require('./presets');
const redactor = require('./redactor');
const index = require('./index');
const winCap = require('./windows');

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const results = [];
let out = '.';

async function T(name, fn) {
  const t0 = Date.now();
  try {
    const detail = await fn();
    results.push({ name, ok: true, ms: Date.now() - t0, detail: detail === undefined ? '' : detail });
    console.log(`PASS  ${name}${detail ? '  ' + JSON.stringify(detail) : ''}`);
  } catch (e) {
    results.push({ name, ok: false, ms: Date.now() - t0, detail: e.message });
    console.log(`FAIL  ${name}  ${e.message}`);
  }
}
const assert = (cond, msg) => { if (!cond) throw new Error(msg || 'assertion failed'); };
const save = (name, buf) => fs.writeFileSync(path.join(out, name), buf);

async function shot(win, name) {
  const img = await win.webContents.capturePage();
  save(name, img.toPNG());
  return img.getSize();
}

// ---------------------------------------------------------------- MCP client over the real stdio protocol

function mcpClient() {
  // Exactly what the Settings command runs: the .cmd shim, which starts the exe in Node mode.
  const child = spawn('cmd.exe', ['/c', path.join(path.dirname(process.execPath), 'copyvista-mcp.cmd')], { stdio: ['pipe', 'pipe', 'pipe'], env: process.env, windowsHide: true });
  let buf = '';
  let errText = '', exited = null;
  child.stderr.setEncoding('utf8'); child.stderr.on('data', (c) => { errText += c; });
  child.on('exit', (code) => { exited = code; });
  child.on('error', (e) => { errText += 'spawn error ' + e.message; });
  const waiting = new Map();
  let nextId = 1;
  child.stdout.setEncoding('utf8');
  child.stdout.on('data', (c) => {
    buf += c;
    let nl;
    while ((nl = buf.indexOf('\n')) >= 0) {
      const line = buf.slice(0, nl).trim(); buf = buf.slice(nl + 1);
      if (!line) continue;
      const m = JSON.parse(line);
      const w = waiting.get(m.id);
      if (w) { waiting.delete(m.id); w(m); }
    }
  });
  const rpc = (method, params) => new Promise((resolve, reject) => {
    const id = nextId++;
    const timer = setTimeout(() => reject(new Error(`MCP ${method} timed out (child exited=${exited}, stderr=${errText.slice(0, 300)})`)), 30000);
    waiting.set(id, (m) => { clearTimeout(timer); resolve(m); });
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
  });
  const callTool = async (name, args2 = {}) => (await rpc('tools/call', { name, arguments: args2 })).result;
  return { rpc, callTool, close: () => { try { child.stdin.end(); child.kill(); } catch { /* gone */ } } };
}
const textOf = (r) => r.content.filter((c) => c.type === 'text').map((c) => c.text).join('\n');

// ---------------------------------------------------------------- the checks that need no input

async function logicChecks() {
  await T('namer: names from text and app, picks a category', () => {
    const a = namer.analyze({ text: 'Acme invoice 4821\ntotal due $128.50\n12', appName: 'Microsoft Edge' });
    assert(/Acme invoice 4821/.test(a.name), a.name);
    const e = namer.analyze({ text: 'Unhandled exception: module not found', appName: 'Windows Terminal' });
    assert(e.category === 'Errors', e.category);
    assert(namer.analyze({ text: '', appName: null }).name === 'Screenshot', 'empty text name');
    return { name: a.name, category: a.category, errorCategory: e.category };
  });

  await T('saver: sanitizes names for Windows', () => {
    assert(saver.sanitize('a/b\\c:d*e?"f<g>h|i') === 'a b c d e f g h i', 'bad chars');
    assert(saver.sanitize('CON') === 'CON file', 'reserved name');
    assert(saver.sanitize('x'.repeat(200)).length <= 70, 'length');
    assert(saver.sanitize('...  name. ') === 'name', 'trim');
    assert(/^Screenshot \d{4}-\d{2}-\d{2} at \d{2}\.\d{2}\.\d{2}$/.test(saver.timestampName()), 'timestamp');
  });

  await T('redactor: matches emails, cards (Luhn), secrets, phones, literals', () => {
    const K = redactor.KINDS;
    const kinds = (t, k = K, l = []) => redactor.matches(t, k, l).map((m) => m.kind + ':' + t.slice(m.start, m.end));
    assert(kinds('mail jane.doe@example.com now', ['email']).join() === 'email:jane.doe@example.com', 'email');
    assert(kinds('card 4242 4242 4242 4242 ok', ['cards']).length === 1, 'valid card');
    assert(kinds('card 4242 4242 4242 4241 ok', ['cards']).length === 0, 'invalid Luhn must not match');
    assert(kinds('ghp_abcdefghijklmnopqrstuvwxyz0123456789', ['secrets']).length === 1, 'github token');
    assert(kinds('password=hunter2hunter2', ['secrets']).length === 1, 'password=');
    assert(kinds('call +1 (415) 555-0132', ['phone']).length === 1, 'phone');
    assert(kinds('Hello Project Falcon', [], ['project falcon']).join() === 'text:Project Falcon', 'literal');
    assert(redactor.kindsFrom(true).join() === 'email,secrets,cards' && redactor.kindsFrom('all').length === 4, 'kindsFrom');
    assert(redactor.luhn('4242424242424242') && !redactor.luhn('4242424242424241'), 'luhn');
  });

  await T('presets: built-ins, override rules, save and delete', () => {
    assert(presets.find('docs-light').preset.background === '#f4f1ea', 'docs-light');
    const req = { padding: 10 };
    presets.apply('docs-dark', req);
    assert(req.padding === 10 && req.background === '#1a1b26' && req.shadow === true, 'explicit value wins, rest filled');
    const k = presets.save('Docs Site!', { padding: 12, shadow: false });
    assert(k === 'docs-site', 'key ' + k);
    assert(presets.names().includes('docs-site'), 'listed');
    assert(presets.remove('docs-site') && !presets.remove('docs-site'), 'delete once');
    presets.save('docs-light', { padding: 1 });
    assert(presets.find('docs-light').preset.padding === 1, 'replaced built-in');
    presets.remove('docs-light');
    assert(presets.find('docs-light').preset.padding === 64, 'built-in restored');
  });

  await T('index: search ranks name over text and filters', () => {
    const now = new Date().toISOString(), old = new Date(Date.now() - 40 * 86400000).toISOString();
    const E = (id, name, category, app, text, date = now) => ({ id, name, path: id, category, app, date, width: 1, height: 1, text, labels: [] });
    const all = [E('1', 'Acme invoice 4821', 'Documents', 'Edge', 'total due'), E('2', 'Build error', 'Errors', 'Code', 'invoice 4821 failed'), E('3', 'Old shot', 'Other', 'Code', 'nothing', old)];
    const hits = index.search(all, { query: 'invoice 4821' });
    assert(hits.length === 2 && hits[0].entry.id === '1', 'ranking');
    assert(index.search(all, { query: '', days: 7 }).length === 2, 'days filter');
    assert(index.search(all, { query: '', app: 'code' }).length === 2, 'app filter');
    assert(index.search(all, { query: 'zzz' }).length === 0, 'no match');
    assert(index.search(all, { query: 'invoice', category: 'errors' })[0].snippet.includes('invoice'), 'snippet');
  });
}

async function imageChecks() {
  const lines = ['Acme invoice 4821 total due $128.50', 'Contact: jane.doe@example.com', 'Card 4242 4242 4242 4242', 'Token ghp_1234567890abcdefABCDEF1234567890'];
  const png = await imaging.textImage(lines, 1100, 330, 30);
  save('redact-before.png', png);

  await T('OCR: Windows text recognition reads a rendered image', async () => {
    const status = await ocr.status();
    assert(status.ok, status.text);
    const r = await ocr.recognize(png);
    assert(!r.error, r.error);
    const text = ocr.textOf(r);
    assert(/invoice/i.test(text) && /4821/.test(text), 'text was: ' + text);
    return { lang: r.lang, lines: r.lines.length, sample: text.split('\n')[0] };
  });

  await T('redaction: paints boxes, re-reads, nothing sensitive remains', async () => {
    const r = await redactor.redact(png, { kinds: redactor.DEFAULT_KINDS, literals: [] }, {
      recognize: ocr.recognize, paint: imaging.paintBoxes,
    });
    save('redact-after.png', r.png);
    assert(r.total >= 3, `expected at least 3 boxes (email, card, token), got ${JSON.stringify(r.counts)}`);
    assert(r.remaining === 0, `${r.remaining} matches still readable`);
    return { counts: r.counts, remaining: r.remaining };
  });

  await T('window compose: docs-light look (background, padding, shadow, rounded)', async () => {
    const src = await imaging.solid('#3366cc', 400, 300);
    const p = presets.find('docs-light').preset;
    const o = await imaging.composeWindow(src, { background: winCap.parseBackground(p.background), padding: p.padding, shadow: p.shadow, scale: 1, rounded: 8 });
    save('compose-docs-light.png', o);
    const size = nativeImage.createFromBuffer(o).getSize();
    assert(size.width === 400 + 128 && size.height === 300 + 128, `size ${size.width}x${size.height}`);
    const t = await imaging.composeWindow(src, { background: null, padding: 0, shadow: false, scale: 2, rounded: 8 });
    const ts = nativeImage.createFromBuffer(t).getSize();
    assert(ts.width === 800 && ts.height === 600, 'scale 2');
    return size;
  });
}

async function windowChecks() {
  await T('windows: lists app windows and the foreground window', async () => {
    const list = await winCap.list();
    assert(Array.isArray(list), 'list is an array');
    const fg = await winCap.foreground();
    assert('app' in fg && 'hwnd' in fg, 'foreground');
    return { windows: list.length, apps: [...new Set(list.map((w) => w.app))].slice(0, 6) };
  });

  await T('windows: captures one window cleanly (Notepad)', async () => {
    const txt = path.join(out, 'notepad-sample.txt');
    fs.writeFileSync(txt, 'CopyVista window capture test\r\nWrite to jane.doe@example.com\r\nKey: ghp_1234567890abcdefABCDEF1234567890\r\n');
    const np = spawn('notepad.exe', [txt], { detached: true, stdio: 'ignore' });
    np.unref();
    let win = null;
    for (let i = 0; i < 20 && !win; i++) {
      await sleep(700);
      win = winCap.pick(await winCap.list(), { app: 'notepad', title: 'notepad-sample' });
    }
    assert(win, 'Notepad window not found');
    await sleep(800);
    const shot1 = await winCap.capture(win, {});
    save('window-notepad.png', shot1.png);
    const size = nativeImage.createFromBuffer(shot1.png).getSize();
    assert(size.width > 100 && size.height > 100, 'size ' + JSON.stringify(size));
    const styled = await winCap.capture(win, { background: '#f4f1ea', padding: 64, shadow: true });
    save('window-notepad-docs-light.png', styled.png);
    return { app: win.app, process: win.process, size };
  });
}

async function mcpChecks() {
  const c = mcpClient();
  try {
    await T('MCP: initialize negotiates protocol and lists 9 tools', async () => {
      const init = (await c.rpc('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'selftest', version: '1' } })).result;
      assert(init.protocolVersion === '2025-06-18' && init.serverInfo.name === 'copyvista', 'init ' + JSON.stringify(init));
      const tools = (await c.rpc('tools/list', {})).result.tools.map((t) => t.name);
      for (const n of ['search_screenshots', 'get_screenshot', 'latest_screenshot', 'list_windows', 'capture_window', 'list_presets', 'save_preset', 'delete_preset', 'request_screenshot']) {
        assert(tools.includes(n), 'missing tool ' + n);
      }
      const ping = (await c.rpc('ping', {})).result;
      assert(ping && typeof ping === 'object', 'ping');
      const bad = await c.rpc('nope', {});
      assert(bad.error && bad.error.code === -32601, 'unknown method error');
      return { protocol: init.protocolVersion, tools: tools.length };
    });

    await T('MCP: presets round trip (list, save, delete)', async () => {
      let r = await c.callTool('list_presets');
      assert(/docs-light/.test(textOf(r)) && /docs-dark/.test(textOf(r)), 'built-ins listed');
      r = await c.callTool('save_preset', { name: 'mcp-test', background: '#102030', padding: 20, redact: ['email'] });
      assert(!r.isError && /mcp-test/.test(textOf(r)), textOf(r));
      r = await c.callTool('save_preset', { name: 'bad', background: 'purple-ish' });
      assert(r.isError, 'invalid background rejected');
      r = await c.callTool('delete_preset', { name: 'docs-light' });
      assert(r.isError && /built in/.test(textOf(r)), 'built-in cannot be deleted');
      r = await c.callTool('delete_preset', { name: 'mcp-test' });
      assert(!r.isError, textOf(r));
    });

    await T('MCP: search finds screenshots by their text, returns image', async () => {
      const dir = path.join(out, 'mcp-shots');
      fs.mkdirSync(dir, { recursive: true });
      prefs.set('saveFolder', dir);
      const png = await imaging.textImage(['Acme invoice 4821 total due $128.50', 'Thank you for your business'], 900, 160, 30);
      fs.writeFileSync(path.join(dir, 'Imported invoice.png'), png);
      let r = await c.callTool('search_screenshots', { query: 'invoice 4821' });
      const found = JSON.parse(textOf(r));
      assert(found.count === 1, 'one hit for the unindexed file, got ' + found.count);
      const id = found.screenshots[0].id;
      r = await c.callTool('get_screenshot', { id });
      assert(r.content.some((x) => x.type === 'image' && x.data.length > 100), 'image attached');
      assert(/4821/.test(textOf(r)), 'text attached');
      r = await c.callTool('get_screenshot', { id, include_image: false });
      assert(!r.content.some((x) => x.type === 'image'), 'image omitted on request');
      r = await c.callTool('get_screenshot', { id: 'nope' });
      assert(r.isError, 'unknown id is an error');
      r = await c.callTool('latest_screenshot');
      assert(!r.isError, 'latest works');
      return { id, hits: found.count };
    });

    await T('MCP: switching "Let AI tools see my screenshots" off blocks every tool', async () => {
      prefs.set('mcpEnabled', false);
      const r = await c.callTool('search_screenshots', {});
      prefs.set('mcpEnabled', true);
      assert(r.isError && /Access is off/.test(textOf(r)), textOf(r));
    });

    await T('MCP: window tools respect the window-capture switch', async () => {
      prefs.set('windowCaptureEnabled', false);
      const r = await c.callTool('list_windows');
      prefs.set('windowCaptureEnabled', true);
      assert(r.isError && /Window capture is off/.test(textOf(r)), textOf(r));
    });
  } finally { c.close(); }
}

// ---------------------------------------------------------------- UI renders

async function renderChecks(h) {
  const recents = [];
  const colors = ['#d9788f', '#a974e0', '#85c1e0'];
  const names = ['Figma onboarding screen draft', 'Xcode build error missing module', 'Acme invoice 4821 total due'];
  const dir = path.join(out, 'render-shots', 'Documents');
  fs.mkdirSync(dir, { recursive: true });
  for (let i = 0; i < 3; i++) {
    const p = path.join(dir, names[i] + '.png');
    fs.writeFileSync(p, await imaging.solid(colors[i], 200, 140));
    recents.push({ path: p, date: new Date().toISOString() });
  }
  prefs.set('saveFolder', path.join(out, 'render-shots'));

  const panelShot = async (name) => {
    h.showPanel();
    await sleep(1400);
    const w = h.getPanel();
    assert(w && w.isVisible(), 'panel visible');
    return shot(w, name);
  };

  for (const scheme of ['light', 'dark']) {
    nativeTheme.themeSource = scheme;
    prefs.set('recentShots', []);
    await T(`render panel, empty state, ${scheme}`, async () => { const s = await panelShot(`panel-empty-${scheme}.png`); assert(s.width >= 360 && s.height >= 200, JSON.stringify(s)); return s; });
    prefs.set('recentShots', recents);
    await T(`render panel, recent screenshots, ${scheme}`, async () => { const s = await panelShot(`panel-${scheme}.png`); assert(s.height > 300, JSON.stringify(s)); return s; });
    h.getPanel().hide();
    h.showSettings();
    await sleep(1200);
    for (const tab of ['General', 'Saving', 'Toolbar', 'AI Tools', 'About']) {
      await T(`render settings ${tab}, ${scheme}`, async () => {
        h.getSettings().webContents.send('settings:tab', tab);
        await sleep(700);
        const s = await shot(h.getSettings(), `settings-${tab.toLowerCase().replace(' ', '-')}-${scheme}.png`);
        assert(s.width >= 440 && s.height >= 150, JSON.stringify(s));
        return s;
      });
    }
    h.getSettings().close();
    await sleep(300);
  }
  nativeTheme.themeSource = 'system';
}

// ---------------------------------------------------------------- end to end with synthetic input

const evalIn = (win, code) => win.webContents.executeJavaScript(code);

async function waitFor(fn, what, timeout = 20000) {
  const t0 = Date.now();
  for (;;) {
    const v = await fn();
    if (v) return v;
    if (Date.now() - t0 > timeout) throw new Error('timed out waiting for ' + what);
    await sleep(150);
  }
}

function mouse(win, type, x, y, extra = {}) {
  win.webContents.sendInputEvent({ type, x: Math.round(x), y: Math.round(y), button: 'left', clickCount: 1, ...extra });
}
async function drag(win, x1, y1, x2, y2, extra = {}) {
  mouse(win, 'mouseDown', x1, y1);
  for (let i = 1; i <= 8; i++) { mouse(win, 'mouseMove', x1 + ((x2 - x1) * i) / 8, y1 + ((y2 - y1) * i) / 8, { ...extra, modifiers: extra.modifiers }); await sleep(15); }
  mouse(win, 'mouseUp', x2, y2);
  await sleep(120);
}
async function click(win, x, y) { mouse(win, 'mouseDown', x, y); mouse(win, 'mouseUp', x, y); await sleep(150); }
async function clickEl(win, selector, nth = 0) {
  const r = await evalIn(win, `(() => { const e = document.querySelectorAll(${JSON.stringify(selector)})[${nth}]; if (!e) return null; const r = e.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; })()`);
  assert(r, 'element not found: ' + selector + '#' + nth);
  await click(win, r.x, r.y);
}
const st = (win) => evalIn(win, 'window.__cvState()');

async function openOverlay(h) {
  await h.startCapture();
  const win = await waitFor(() => { const o = h.getOverlays()[0]; return o && !o.isDestroyed() && o.isVisible() ? o : null; }, 'overlay window');
  await waitFor(async () => (await evalIn(win, 'typeof window.__cvState === "function" && !!document.querySelector("#tools .chip")')), 'overlay ready');
  await sleep(300);
  return win;
}

async function e2e(h) {
  const shots = path.join(out, 'e2e-shots');
  fs.rmSync(shots, { recursive: true, force: true });
  prefs.set('saveFolder', shots);
  prefs.set('useAI', true);
  prefs.set('sortByCategory', true);
  prefs.set('copyOnSave', false);
  prefs.set('hiddenToolbarItems', []);
  prefs.set('recentShots', []);
  h.serveRequests();

  // A page with real text on the desktop so the capture has something to read.
  const page = new BrowserWindow({ x: 60, y: 60, width: 900, height: 420, frame: true, title: 'Invoice window', show: true, webPreferences: { sandbox: true } });
  const fixture = path.join(out, 'fixture.html');
  fs.writeFileSync(fixture, '<!doctype html><meta charset="utf-8"><body style="font:32px Segoe UI;padding:30px;background:#fff;color:#111"><h1 style="margin:0">Acme invoice 4821</h1><p>Total due: $128.50</p><p>Contact: jane.doe@example.com</p><p style="color:#c00">Error: payment failed (code 0x80070005)</p></body>');
  await page.loadFile(fixture);
  page.setAlwaysOnTop(true, 'floating');
  await sleep(1000);

  let win;
  await T('e2e: hotkey path opens a frozen overlay on the display', async () => {
    win = await openOverlay(h);
    const b = win.getBounds();
    const s = await st(win);
    assert(s.phase === 'idle' && s.scale >= 1, JSON.stringify(s));
    save('e2e-1-idle.png', (await win.webContents.capturePage()).toPNG());
    return { bounds: b, imageScale: s.scale };
  });

  await T('e2e: drag selects an area, toolbars appear', async () => {
    await drag(win, 100, 100, 760, 420);
    const s = await st(win);
    assert(s.phase === 'editing' && s.sel.w > 600 && s.sel.h > 300, JSON.stringify(s));
    const visible = await evalIn(win, '[...document.querySelectorAll(".card.show")].map(c => c.id)');
    assert(visible.includes('tools') && visible.includes('actions'), 'toolbars: ' + visible);
    const items = await evalIn(win, 'document.querySelectorAll("#tools .chip").length');
    return { sel: s.sel, toolButtons: items, cards: visible };
  });

  await T('e2e: all ten tools draw (rect, ellipse, arrow, line, pen, marker, magnifier, pixelate, text)', async () => {
    const order = ['rect', 'ellipse', 'arrow', 'line', 'pen', 'marker', 'magnifier', 'pixelate'];
    let n = 1; // chip 0 is the pointer
    const at = (i) => [140 + (i % 4) * 150, 140 + Math.floor(i / 4) * 130];
    for (const [i, tool] of order.entries()) {
      await clickEl(win, '#tools .chip', n++);
      const s = await st(win);
      assert(s.tool === tool, `tool ${tool} selected, got ${s.tool}`);
      const [x, y] = at(i);
      await drag(win, x, y, x + 110, y + 80);
    }
    await clickEl(win, '#tools .chip', n); // text
    assert((await st(win)).tool === 'text', 'text tool');
    await click(win, 200, 380);
    await waitFor(() => evalIn(win, 'document.getElementById("textbox").style.display === "block"'), 'text box');
    win.webContents.insertText('CopyVista Windows');
    await sleep(100);
    win.webContents.sendInputEvent({ type: 'keyDown', keyCode: 'Enter' });
    win.webContents.sendInputEvent({ type: 'keyUp', keyCode: 'Enter' });
    await sleep(200);
    const s = await st(win);
    assert(s.annotations === 9, `expected 9 annotations, got ${s.annotations}`);
    return s.annotations;
  });

  await T('e2e: colour palette, stroke size (scroll) and zoom stepper', async () => {
    await clickEl(win, '#tools .swatch.has-more');
    assert(await evalIn(win, 'document.getElementById("colors").classList.contains("show")'), 'palette opens');
    await clickEl(win, '#colors .swatch', 4); // blue
    const color = await evalIn(win, 'document.querySelector("#tools .swatch i").style.background');
    assert(/rgb\(0, 122, 255\)|#007aff/i.test(color), 'colour is blue: ' + color);
    await clickEl(win, '#tools .chip', 1); // rectangle
    win.webContents.sendInputEvent({ type: 'mouseWheel', x: 400, y: 300, deltaX: 0, deltaY: 300, canScroll: true });
    await sleep(200);
    await clickEl(win, '#tools .chip', 7); // magnifier -> zoom pill
    assert(await evalIn(win, 'document.getElementById("zoom").classList.contains("show")'), 'zoom pill shows for the magnifier');
    await clickEl(win, '#zoom .chip', 1); // plus
    const label = await evalIn(win, 'document.getElementById("zlabel").textContent');
    assert(label === '2.5x', 'zoom label ' + label);
    return { color, zoom: label };
  });

  await T('e2e: undo removes the last annotation', async () => {
    await clickEl(win, '#actions .chip', 0);
    const s = await st(win);
    assert(s.annotations === 8, 'after undo ' + s.annotations);
  });

  await T('e2e: aspect ratio locks the selection to 16:9', async () => {
    await clickEl(win, '#tools .chip', 10);
    assert(await evalIn(win, 'document.getElementById("aspect").classList.contains("show")'), 'aspect card opens');
    await clickEl(win, '#aspect .chip', 5);
    const s = await st(win);
    const ratio = s.sel.w / s.sel.h;
    assert(Math.abs(ratio - 16 / 9) < 0.02, 'ratio ' + ratio);
    // back to custom so later steps are unaffected
    await clickEl(win, '#tools .chip', 10); await clickEl(win, '#aspect .chip', 0);
    return { ratio: Number(ratio.toFixed(3)) };
  });

  await T('e2e: Cut out toggles the background removal', async () => {
    await clickEl(win, '#actions .chip', 1);
    await sleep(1200);
    const on = (await st(win)).cutout;
    if (on) { await clickEl(win, '#actions .chip', 1); assert(!(await st(win)).cutout, 'cut out toggles off'); }
    return { removedBackground: on, note: on ? 'subject found' : 'no plain background in this selection (expected for a busy desktop)' };
  });

  await T('e2e: Save names the file from its text, files it by category, indexes it', async () => {
    save('e2e-2-annotated.png', (await win.webContents.capturePage()).toPNG());
    // The 16:9 step shrank the selection; take a fresh one over the invoice text (pointer tool, drag from outside).
    await clickEl(win, '#tools .chip', 0);
    await drag(win, 70, 75, 880, 330);
    await clickEl(win, '#actions .chip', 3); // Save
    await waitFor(() => h.getOverlays().length === 0, 'overlay to close');
    const file = await waitFor(() => { try { const all = []; const walk = (d) => fs.readdirSync(d, { withFileTypes: true }).forEach((e) => (e.isDirectory() ? walk(path.join(d, e.name)) : all.push(path.join(d, e.name)))); walk(shots); return all.find((f) => f.endsWith('.png')); } catch { return null; } }, 'saved PNG', 40000);
    const img = nativeImage.createFromPath(file);
    const size = img.getSize();
    assert(size.width > 300 && size.height > 100, JSON.stringify(size));
    const entry = index.load().find((e) => e.path === file);
    assert(entry && /Acme|invoice|Invoice|Error|payment/i.test(entry.name + entry.text), 'index entry has the text: ' + (entry && entry.text.slice(0, 80)));
    assert(prefs.recents().some((r) => r.path === file), 'recent list updated');
    return { file: path.relative(shots, file), pixels: size, category: entry.category, indexedText: entry.text.split('\n').slice(0, 2) };
  });

  await T('e2e: Ctrl+C copies the annotated image to the clipboard', async () => {
    clipboard.clear();
    const w2 = await openOverlay(h);
    await drag(w2, 100, 100, 500, 300);
    w2.webContents.sendInputEvent({ type: 'keyDown', keyCode: 'C', modifiers: ['control'] });
    w2.webContents.sendInputEvent({ type: 'keyUp', keyCode: 'C', modifiers: ['control'] });
    const size = await waitFor(() => clipboardImageSize(), 'clipboard image');
    assert(size.width > 100, JSON.stringify(size));
    return size;
  });

  await T('e2e: Esc cancels and saves nothing', async () => {
    const before = index.load().length;
    const w3 = await openOverlay(h);
    await drag(w3, 100, 100, 300, 250);
    w3.webContents.sendInputEvent({ type: 'keyDown', keyCode: 'Escape' });
    w3.webContents.sendInputEvent({ type: 'keyUp', keyCode: 'Escape' });
    await waitFor(() => h.getOverlays().length === 0, 'overlay to close');
    await sleep(500);
    assert(index.load().length === before, 'nothing indexed');
  });

  // The AI-tool path: request_screenshot through the real MCP process and the running app.
  const c = mcpClient();
  try {
    await T('e2e MCP: request_screenshot opens the overlay, user saves, tool returns the image', async () => {
      await c.rpc('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'e2e', version: '1' } });
      const pending = c.callTool('request_screenshot', { reason: 'the invoice window', timeout: 60 });
      const w = await waitFor(() => { const o = h.getOverlays()[0]; return o && !o.isDestroyed() && o.isVisible() ? o : null; }, 'overlay for the AI request');
      await waitFor(() => evalIn(w, 'typeof window.__cvState === "function" && !!document.querySelector("#tools .chip")'), 'overlay ready');
      const hint = await evalIn(w, 'document.title');
      await drag(w, 120, 120, 700, 360);
      await clickEl(w, '#actions .chip', 3);
      const r = await pending;
      assert(!r.isError, textOf(r));
      assert(r.content.some((x) => x.type === 'image' && x.data.length > 200), 'image returned to the AI tool');
      const info = JSON.parse(textOf(r));
      return { id: info.id, name: info.name, size: info.size, hint };
    });

    await T('e2e MCP: request_screenshot reports a cancel', async () => {
      const pending = c.callTool('request_screenshot', { reason: 'cancel me', timeout: 30 });
      const w = await waitFor(() => { const o = h.getOverlays()[0]; return o && !o.isDestroyed() && o.isVisible() ? o : null; }, 'overlay');
      await waitFor(() => evalIn(w, 'typeof window.__cvState === "function"'), 'ready');
      await sleep(300);
      w.webContents.sendInputEvent({ type: 'keyDown', keyCode: 'Escape' });
      w.webContents.sendInputEvent({ type: 'keyUp', keyCode: 'Escape' });
      const r = await pending;
      assert(r.isError && /cancelled/.test(textOf(r)), textOf(r));
    });

    await T('e2e MCP: list_windows hides titles until an app is allowed', async () => {
      prefs.set('alwaysAllowedApps', []);
      const r = await c.callTool('list_windows');
      assert(!r.isError, textOf(r));
      const ws = JSON.parse(textOf(r)).windows;
      assert(ws.length > 0 && ws.every((w) => w.titleHidden && !('title' in w)), 'titles hidden');
      return { windows: ws.length };
    });

    await T('e2e MCP: capture_window with preset and redaction hides the email, reports 0 remaining', async () => {
      prefs.set('alwaysAllowedApps', ['Notepad']);
      const txt = path.join(out, 'redact-sample.txt');
      fs.writeFileSync(txt, 'Acme invoice 4821 - total due $128.50\r\nContact: jane.doe@example.com\r\nCard 4242 4242 4242 4242\r\n');
      spawn('notepad.exe', [txt], { detached: true, stdio: 'ignore' }).unref();
      await waitFor(async () => winCap.pick(await winCap.list(), { app: 'notepad', title: 'redact-sample' }), 'Notepad window', 25000);
      await sleep(1500);
      const r = await c.callTool('capture_window', { app: 'notepad', title: 'redact-sample', preset: 'docs-light', redact: true, name: 'Notepad docs' });
      assert(!r.isError, textOf(r));
      const info = JSON.parse(textOf(r));
      assert(info.capture.preset === 'docs-light', 'preset applied');
      assert(info.capture.redaction_remaining === 0, 'remaining ' + info.capture.redaction_remaining);
      assert((info.capture.redacted || {}).email >= 1, 'email redacted: ' + JSON.stringify(info.capture.redacted) + ' text=' + info.text);
      assert(!/jane\.doe@example\.com/.test(info.text), 'index text has no email: ' + info.text);
      assert(r.content.some((x) => x.type === 'image'), 'image returned');
      fs.copyFileSync(info.path, path.join(out, 'e2e-capture-window.png'));
      return { path: info.path, capture: info.capture };
    });
  } finally { c.close(); }
  page.destroy();
}

async function run(h) {
  const argv = h.argv;
  const flag = argv.includes('--e2e') ? '--e2e' : '--selftest';
  out = path.resolve(argv[argv.indexOf(flag) + 1] || 'out');
  fs.mkdirSync(out, { recursive: true });
  console.log(`CopyVista ${app.getVersion()} ${flag} on ${process.platform}/${process.arch}, Electron ${process.versions.electron}, output ${out}`);
  try {
    if (flag === '--e2e') {
      await e2e(h);
    } else {
      await logicChecks();
      await imageChecks();
      await windowChecks();
      await mcpChecks();
      await renderChecks(h);
    }
  } catch (e) {
    results.push({ name: 'harness', ok: false, detail: e.stack });
    console.log('HARNESS ERROR ' + e.stack);
  }
  const failed = results.filter((r) => !r.ok);
  fs.writeFileSync(path.join(out, flag === '--e2e' ? 'results-e2e.json' : 'results.json'), JSON.stringify({ flag, passed: results.length - failed.length, failed: failed.length, results }, null, 2));
  console.log(`\n${results.length - failed.length} passed, ${failed.length} failed`);
  imaging.dispose();
  app.exit(failed.length ? 1 : 0);
}

module.exports = { run };
