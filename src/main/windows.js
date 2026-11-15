'use strict';
// Clean screenshots of one app's window (no desktop, taskbar or cursor), for AI tools that ask through MCP.
const fs = require('fs');
const ocr = require('./ocr');
const imaging = require('./imaging');

const script = ocr.script('wincap.ps1');

async function list() {
  const out = await ocr.powershell(script, ['-Mode', 'list'], { timeout: 30000 });
  const data = out ? JSON.parse(out) : [];
  return Array.isArray(data) ? data : [data];
}

async function foreground() {
  return JSON.parse(await ocr.powershell(script, ['-Mode', 'foreground'], { timeout: 15000 }));
}

/** Titles can be private (tab names, document names), so they're only shown for allowed apps. */
function describe(windows, allowed) {
  const ok = new Set(allowed.map((a) => a.toLowerCase()));
  return windows.map((w) => {
    const d = { id: w.id, app: w.app, process: w.process, size: `${w.width}x${w.height}`, visible: w.visible, frontmost: w.frontmost };
    if (ok.has(String(w.process).toLowerCase())) d.title = w.title; else d.titleHidden = true;
    return d;
  });
}

/** The window the request means: an exact id, else the app (name or process contains `app`), preferring one whose
 *  title contains `title`, then a visible one, then the biggest. */
function pick(windows, { app, title, id }) {
  if (id !== undefined && id !== null) return windows.find((w) => Number(w.id) === Number(id)) || null;
  const a = String(app || '').trim().toLowerCase();
  if (!a) return null;
  const ofApp = windows.filter((w) => String(w.app).toLowerCase().includes(a) || String(w.process).toLowerCase().includes(a));
  const t = String(title || '').toLowerCase();
  const titled = t ? ofApp.filter((w) => String(w.title).toLowerCase().includes(t)) : ofApp;
  const pool = titled.length ? titled : ofApp;
  return pool.reduce((best, w) => {
    if (!best) return w;
    if (best.visible !== w.visible) return w.visible ? w : best;
    if (best.frontmost !== w.frontmost) return w.frontmost ? w : best;
    return w.width * w.height > best.width * best.height ? w : best;
  }, null);
}

function isValidBackground(text) {
  const t = String(text).trim().toLowerCase();
  return ['transparent', 'none', 'white', 'black', 'gray', 'grey'].includes(t) || /^#?[0-9a-f]{6}$/.test(t);
}

/** "transparent" (default), "white", "black", or a hex colour like "#1a1b26" → a CSS colour, or null for transparent. */
function parseBackground(text) {
  const t = String(text || '').trim().toLowerCase();
  if (!t || t === 'transparent' || t === 'none') return null;
  if (t === 'white') return '#ffffff';
  if (t === 'black') return '#000000';
  if (t === 'gray' || t === 'grey') return '#808080';
  const hex = t.replace(/^#/, '');
  return /^[0-9a-f]{6}$/.test(hex) ? `#${hex}` : null;
}

/**
 * Captures one window. options: { shadow, scale (1-3), background (text), padding, includeMenus }.
 * Returns { png: Buffer, included, width, height }.
 */
async function capture(win, options = {}) {
  const tmp = ocr.tempFile('png');
  let info;
  try {
    const args = ['-Mode', 'capture', '-Hwnd', String(win.id), '-Out', tmp];
    if (options.includeMenus) args.push('-Menus');
    info = JSON.parse(await ocr.powershell(script, args, { timeout: 45000 }));
    const raw = fs.readFileSync(tmp);
    const background = parseBackground(options.background);
    const padding = Math.min(200, Math.max(0, Number(options.padding) || 0));
    const scale = Math.min(3, Math.max(1, Number(options.scale) || 1));
    const needsCompose = background || padding || options.shadow || scale !== 1 || (!info.maximized && !options.includeMenus);
    // Windows 11 windows have rounded corners; PrintWindow returns a rectangle, so the corners are cut here.
    const rounded = info.maximized || options.includeMenus ? 0 : 8;
    const png = needsCompose ? await imaging.composeWindow(raw, { background, padding, shadow: !!options.shadow, scale, rounded }) : raw;
    return { png, included: info.included, width: info.width, height: info.height };
  } finally {
    fs.rm(tmp, { force: true }, () => {});
  }
}

module.exports = { list, foreground, describe, pick, capture, isValidBackground, parseBackground };
