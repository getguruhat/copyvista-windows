'use strict';
// `CopyVista.exe --mcp`: a Model Context Protocol server on stdin/stdout, so Claude Code, Codex and other MCP
// clients can search and look at the user's CopyVista screenshots.
//
// Reading goes through the screenshot index and needs no running app. Everything is off until the user turns on
// "Let AI tools see my screenshots" in CopyVista's Settings (on by default). A client can only see screenshots
// CopyVista saved (or that sit in its save folder), by id, and can only ask for a new one: the user still picks
// the area and presses Save.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const { spawn } = require('child_process');
const ocr = require('./ocr');
const ROOT = path.join(__dirname, '..', '..');
const VERSION = require(path.join(ROOT, 'package.json')).version;
const prefs = require('./prefs');
const index = require('./index');
const presets = require('./presets');
const redactor = require('./redactor');
const requests = require('./requests');

const SUPPORTED = ['2025-06-18', '2025-03-26', '2024-11-05'];

const INSTRUCTIONS = `CopyVista is the user's screenshot tool. It names and files every screenshot by what it shows and keeps the text found in it, so you can find one by content. Use search_screenshots (an empty query lists the newest) and get_screenshot to see an image. Only open screenshots that relate to what the user asked, and don't repeat private details from unrelated ones. If the user needs to show you something on screen, call request_screenshot once: it opens CopyVista for them to pick an area and waits. Don't call it again if they cancel. To get a clean screenshot of an app's window (for a website, docs or a bug report), call list_windows if you need to see what is open, then capture_window. It captures just that window without the desktop or cursor, saves a PNG in the user's CopyVista folder and returns its path, so copy that file into the project. The user may be asked to approve; if they say no, don't ask again. For documentation, pass preset (see list_presets) so every image matches, and redact whenever the image will be published: it blacks out emails, keys and card numbers, and the result's capture.redaction_remaining should be 0. To show an open menu or popover, open it first and pass include_menus. If a tool says access is off, tell the user to turn on "Let AI tools see my screenshots" in CopyVista Settings; don't try to work around it.`;

const prop = (type, description, extra = {}) => ({ type, description, ...extra });
const tool = (name, title, description, properties = {}, required = [], readOnly = true) => ({
  name, title, description,
  inputSchema: { type: 'object', properties, required },
  annotations: { title, readOnlyHint: readOnly, destructiveHint: false, openWorldHint: false },
});

const idProp = { id: prop('string', "The screenshot's id, from search_screenshots.") };
const imageProp = { include_image: prop('boolean', 'Attach the image itself. Default true. Set false to get only the text CopyVista read from it.') };
const redactSchema = (description) => ({ description, oneOf: [{ type: 'boolean' }, { type: 'array', items: { type: 'string' } }] });

const TOOLS = [
  tool('search_screenshots', 'Search screenshots',
    'Find the user\'s screenshots by what they show. Every word of the query must match the file name, folder, app, recognised objects or the text read from the image. An empty query returns the newest. Returns ids, names, dates and a text snippet, not images.',
    {
      query: prop('string', 'Words to look for, e.g. "invoice 4821" or "build error".'),
      app: prop('string', 'Only screenshots taken in this app, e.g. Code.'),
      category: prop('string', 'Only this folder/category, e.g. Code, Errors, Documents.'),
      days: prop('integer', 'Only screenshots from the last N days.'),
      limit: prop('integer', 'How many, up to 25. Default 10.'),
    }),
  tool('get_screenshot', 'Get screenshot',
    "One screenshot: its details, the text CopyVista read from it and, unless turned off, the image (scaled to at most 1568 px).",
    { ...idProp, ...imageProp }, ['id']),
  tool('latest_screenshot', 'Latest screenshot',
    'The most recent screenshot, with its text and image. Use when the user says "my last screenshot" or "the screenshot I just took".', imageProp),
  tool('list_windows', 'List open windows',
    "The windows open on the user's PC, by app, with size and whether they are visible. Titles are only shown for apps the user has allowed. Use it to pick an app or window for capture_window. Needs \"Let AI tools capture app windows\" turned on in CopyVista Settings."),
  tool('capture_window', 'Capture an app window',
    "Takes a clean screenshot of one app window (no desktop, taskbar or cursor; rounded corners stay transparent) and saves it as a PNG in the user's CopyVista folder. Returns the file path and the image. The user is asked to approve unless they allowed that app before. The window must be visible (not minimized).",
    {
      app: prop('string', 'App name or process name, e.g. Notepad or chrome.'),
      title: prop('string', 'Part of the window title, to pick one of several windows.'),
      window_id: prop('integer', 'Exact id from list_windows. Overrides app and title.'),
      shadow: prop('boolean', "Include a drop shadow behind the window. Default false."),
      scale: prop('integer', "Size multiplier, 1 to 3, relative to the window's own pixels. Default 1."),
      background: prop('string', 'transparent (default), white, black, or a hex colour like #1a1b26.'),
      padding: prop('integer', 'Margin around the window in pixels, 0 to 200, filled with the background. Default 0.'),
      name: prop('string', 'File name without extension. Defaults to the app and window title.'),
      bring_to_front: prop('boolean', "Activate the app first. Default false. Don't use it with include_menus: switching apps closes open menus."),
      preset: prop('string', 'A saved look from list_presets (e.g. docs-light), so every image in a set matches. Anything else you pass here overrides the preset.'),
      redact: redactSchema('Black out sensitive text before the image is saved. true = emails, secrets (API keys, tokens, private keys) and card numbers. Or a list of kinds: email, secrets, cards, phone, or "all". The result says how many were hidden and whether any are still readable (redaction_remaining should be 0). Use it for anything that will be published.'),
      redact_text: prop('array', "Extra exact strings to black out wherever they appear, e.g. a person's name or an internal host name (3+ characters each).", { items: { type: 'string' } }),
      include_menus: prop('boolean', "Also capture the app's open menus, popovers and tooltips that overlap the window, in place. Open the menu first (for example by clicking it); it closes if the app loses focus. Approve the app with \"Always allow\" beforehand, because the permission question itself would close the menu."),
      delay: prop('number', 'Seconds to wait before capturing, 0 to 10. Use it after hovering something so a tooltip has time to appear.'),
      ...imageProp,
    }, [], false),
  tool('list_presets', 'List style presets',
    'The saved looks for window captures (background, padding, shadow, scale, redaction). Built-in: docs-light and docs-dark. Pass a name to capture_window as `preset`.'),
  tool('save_preset', 'Save a style preset',
    'Saves or replaces a named look for window captures so every screenshot in a set of docs matches. Only the fields you give are stored. Saving under a built-in name replaces it until deleted.',
    {
      name: prop('string', 'Letters, digits, - or _, up to 32 characters, e.g. docs-site.'),
      background: prop('string', 'transparent, white, black, gray or a hex colour like #f4f1ea.'),
      padding: prop('integer', 'Margin around the window in pixels, 0 to 200.'),
      shadow: prop('boolean', 'Include a drop shadow.'),
      scale: prop('integer', 'Size multiplier, 1 to 3.'),
      redact: redactSchema('true, or a list of kinds (email, secrets, cards, phone, all), to black out sensitive text on every capture made with this preset. An empty list turns redaction off.'),
    }, ['name'], false),
  tool('delete_preset', 'Delete a style preset',
    "Deletes a saved preset. A built-in preset that had been replaced comes back. Built-ins can't be removed.",
    { name: prop('string', "The preset's name.") }, ['name'], false),
  tool('request_screenshot', 'Ask the user for a screenshot',
    'Opens CopyVista on the user\'s screen so they can select an area and press Save or Copy, then returns that screenshot. They stay in control and can cancel. Use when you need to see something on their screen. Waits up to 90 seconds.',
    {
      reason: prop('string', 'Shown to the user, e.g. "the error in your terminal". Keep it short.'),
      timeout: prop('integer', 'Seconds to wait, 10 to 300. Default 90.'),
      ...imageProp,
    }, [], false),
];

// ---------------------------------------------------------------- results

const pretty = (o) => JSON.stringify(o, null, 2);
const json = (o) => ({ content: [{ type: 'text', text: pretty(o) }], isError: false });
const failure = (message) => ({ content: [{ type: 'text', text: message }], isError: true });

const ACCESS_OFF = 'Access is off. Ask the user to turn on "Let AI tools see my screenshots" in CopyVista Settings (tray icon → gear).';

function summary(e, snip) {
  const d = { id: e.id, name: e.name, date: e.date, size: `${e.width}x${e.height}`, path: e.path };
  if (e.category) d.category = e.category;
  if (e.app) d.app = e.app;
  if (e.labels && e.labels.length) d.objects = e.labels;
  if (snip) d.match = snip;
  return d;
}

/** PNG (or JPEG if the PNG is large) no bigger than maxSide pixels, as base64. Transparent areas become white.
 *  Done with System.Drawing in PowerShell, because this process runs as plain Node (Electron's GUI exe can't do stdio). */
async function encodedImage(file, maxSide = 1568) {
  try {
    const out = await ocr.powershell(ocr.script('scale.ps1'), ['-Path', file, '-Max', String(maxSide)], { timeout: 30000 });
    const d = JSON.parse(out);
    return d.base64 ? { base64: d.base64, mime: d.mime } : null;
  } catch {
    return null;
  }
}

async function describe(e, includeImage, extra = {}) {
  const info = { ...summary(e), ...extra };
  info.text = e.text ? e.text : '(no text found)';
  const content = [{ type: 'text', text: pretty(info) }];
  if (includeImage) {
    const image = await encodedImage(e.path);
    content.push(image ? { type: 'image', data: image.base64, mimeType: image.mime } : { type: 'text', text: "The image file couldn't be read." });
  }
  return { content, isError: false };
}

function problem(answer) {
  switch (answer && answer.status) {
    case 'cancelled': return failure("The user cancelled. Don't ask again unless they ask you to.");
    case 'denied': return failure(answer.message || "The user said no. Don't ask again unless they ask you to.");
    case 'busy': return failure('CopyVista is already capturing. Try again in a moment.');
    default: return failure((answer && answer.message) || "CopyVista couldn't take the screenshot.");
  }
}

// ---------------------------------------------------------------- talking to the running app

function appRunning() {
  try {
    const pid = Number(fs.readFileSync(requests.pidFile, 'utf8'));
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
}

async function ensureAppRunning() {
  if (appRunning()) return true;
  const packaged = path.basename(process.execPath).toLowerCase() === 'copyvista.exe';
  const args = packaged ? [] : [ROOT];
  const env = { ...process.env };
  delete env.ELECTRON_RUN_AS_NODE;
  try {
    spawn(process.execPath, args, { detached: true, stdio: 'ignore', env }).unref();
  } catch {
    return false;
  }
  const deadline = Date.now() + 15000;
  while (Date.now() < deadline) {
    if (appRunning()) { await sleep(1500); return true; }
    await sleep(250);
  }
  return false;
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** Hands a request to the running CopyVista app and waits for its answer. */
async function roundTrip(payload, timeoutSeconds) {
  if (!(await ensureAppRunning())) {
    return { failure: failure("CopyVista isn't running and couldn't be opened. Ask the user to open CopyVista from the Start menu.") };
  }
  const id = crypto.randomBytes(6).toString('hex');
  requests.writeRequest(id, { ...payload, created: Date.now() / 1000 });
  try {
    const deadline = Date.now() + timeoutSeconds * 1000;
    while (Date.now() < deadline) {
      const answer = requests.readResponse(id);
      if (answer) return { answer };
      await sleep(400);
    }
    return { failure: failure("CopyVista didn't answer in time. The user may not have responded.") };
  } finally {
    requests.cleanup(id);
  }
}

async function fromEntry(answer, includeImage, extra) {
  const entry = index.load().find((e) => e.id === answer.entry);
  if (!entry) return failure("The screenshot was saved but couldn't be found in the index.");
  return describe(entry, includeImage, extra);
}

// ---------------------------------------------------------------- tool calls

function isValidBackground(v) {
  const t = String(v).trim().toLowerCase();
  if (['transparent', 'none', 'white', 'black', 'gray', 'grey'].includes(t)) return true;
  return /^#?[0-9a-f]{6}$/.test(t);
}

function savePreset(args) {
  const preset = {};
  if (args.background !== undefined) {
    if (!isValidBackground(args.background)) return failure('background must be transparent, white, black, gray or a hex colour like #f4f1ea.');
    preset.background = args.background;
  }
  if (Number.isInteger(args.padding)) preset.padding = Math.min(200, Math.max(0, args.padding));
  if (typeof args.shadow === 'boolean') preset.shadow = args.shadow;
  if (Number.isInteger(args.scale)) preset.scale = Math.min(3, Math.max(1, args.scale));
  if (args.redact !== undefined) preset.redact = redactor.kindsFrom(args.redact).sort();
  if (!Object.keys(preset).length) return failure('Give at least one of background, padding, shadow, scale or redact.');
  try {
    const saved = presets.save(args.name || '', preset);
    return json({ saved, summary: presets.summary(preset) });
  } catch (e) {
    return failure(e.message);
  }
}

async function call(name, args) {
  if (prefs.get('mcpEnabled') === false) return failure(ACCESS_OFF);
  const folder = prefs.get('saveFolder');
  const includeImage = args.include_image !== false;
  switch (name) {
    case 'search_screenshots': {
      const entries = await index.sync(folder);
      const limit = Math.min(25, Math.max(1, Number(args.limit) || 10));
      const hits = index.search(entries, { query: args.query || '', app: args.app, category: args.category, days: args.days, limit });
      return json({ count: hits.length, screenshots: hits.map((h) => summary(h.entry, h.snippet)) });
    }
    case 'get_screenshot': {
      const entries = await index.sync(folder);
      const entry = entries.find((e) => e.id === (args.id || ''));
      if (!entry) return failure(`No screenshot with id "${args.id || ''}". Use search_screenshots to find ids.`);
      return describe(entry, includeImage);
    }
    case 'latest_screenshot': {
      const entries = await index.sync(folder);
      if (!entries.length) return failure('There are no screenshots yet.');
      const latest = entries.reduce((a, b) => (new Date(b.date) > new Date(a.date) ? b : a));
      return describe(latest, includeImage);
    }
    case 'list_presets':
      return json({
        presets: Object.entries(presets.all()).sort(([a], [b]) => a.localeCompare(b)).map(([n, p]) => ({
          name: n, summary: presets.summary(p), builtIn: presets.isBuiltIn(n), ...p,
        })),
      });
    case 'save_preset':
      return savePreset(args);
    case 'delete_preset': {
      const key = presets.key(args.name);
      if (presets.remove(args.name)) return json({ deleted: key });
      return failure(presets.builtIn[key] ? `"${key}" is built in and can't be deleted.` : `No saved preset called "${args.name}". Use list_presets.`);
    }
    case 'list_windows':
    case 'capture_window': {
      if (prefs.get('windowCaptureEnabled') === false) {
        return failure('Window capture is off. Ask the user to turn on "Let AI tools capture app windows" in CopyVista Settings → AI Tools.');
      }
      if (name === 'list_windows') {
        const r = await roundTrip({ kind: 'list_windows' }, 20);
        if (r.failure) return r.failure;
        if (!r.answer || r.answer.status !== 'ok') return problem(r.answer);
        return json({ windows: r.answer.windows || [] });
      }
      const payload = { kind: 'window' };
      for (const k of ['app', 'title', 'window_id', 'shadow', 'scale', 'background', 'padding', 'name', 'bring_to_front', 'preset', 'redact', 'redact_text', 'include_menus', 'delay']) {
        if (args[k] !== undefined) payload[k] = args[k];
      }
      if (payload.app === undefined && payload.window_id === undefined) return failure('Give an app name or a window_id from list_windows.');
      if (typeof args.preset === 'string' && !presets.find(args.preset)) {
        return failure(`No preset called "${args.preset}". Available: ${presets.names().join(', ')}.`);
      }
      const r = await roundTrip(payload, 90);
      if (r.failure) return r.failure;
      if (r.answer && r.answer.status === 'saved') return fromEntry(r.answer, includeImage, { window: r.answer.window || {}, capture: r.answer.capture || {} });
      return problem(r.answer);
    }
    case 'request_screenshot': {
      const reason = String(args.reason || '').trim().slice(0, 120);
      const r = await roundTrip({ kind: 'screenshot', reason }, Math.min(300, Math.max(10, Number(args.timeout) || 90)));
      if (r.failure) return r.failure;
      if (r.answer && r.answer.status === 'saved') return fromEntry(r.answer, includeImage);
      return problem(r.answer);
    }
    default:
      return failure(`unknown tool ${name}`);
  }
}

// ---------------------------------------------------------------- JSON-RPC over stdio

const send = (o) => process.stdout.write(JSON.stringify(o) + '\n');
const reply = (id, result) => send({ jsonrpc: '2.0', id, result });

async function handle(message) {
  if (!message || typeof message.method !== 'string' || message.id === undefined) return;
  const { id, method } = message;
  const params = message.params || {};
  switch (method) {
    case 'initialize': {
      const requested = params.protocolVersion || '';
      return reply(id, {
        protocolVersion: SUPPORTED.includes(requested) ? requested : SUPPORTED[0],
        capabilities: { tools: {} },
        serverInfo: { name: 'copyvista', title: 'CopyVista', version: VERSION },
        instructions: INSTRUCTIONS,
      });
    }
    case 'ping': return reply(id, {});
    case 'tools/list': return reply(id, { tools: TOOLS });
    case 'tools/call': {
      let result;
      try { result = await call(params.name || '', params.arguments || {}); } catch (e) { result = failure(`${params.name} failed: ${e.message}`); }
      return reply(id, result);
    }
    default:
      return send({ jsonrpc: '2.0', id, error: { code: -32601, message: `method not found: ${method}` } });
  }
}

function run() {
  let buffer = '';
  let chain = Promise.resolve();
  process.stdin.setEncoding('utf8');
  process.stdin.on('data', (chunk) => {
    buffer += chunk;
    let nl;
    while ((nl = buffer.indexOf('\n')) >= 0) {
      const line = buffer.slice(0, nl).trim();
      buffer = buffer.slice(nl + 1);
      if (!line) continue;
      let message;
      try { message = JSON.parse(line); } catch { send({ jsonrpc: '2.0', id: null, error: { code: -32700, message: 'parse error' } }); continue; }
      // Calls run one at a time, in order, like the Mac server.
      chain = chain.then(() => handle(message)).catch(() => {});
    }
  });
  process.stdin.on('end', () => chain.then(() => process.exit(0)));
}

module.exports = { run, TOOLS, call, encodedImage };
