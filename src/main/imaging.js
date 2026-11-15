'use strict';
// Image work that needs a canvas (painting boxes, backgrounds, padding, shadows, rounded corners) runs in one hidden
// window, so the main process needs no native modules. PNG bytes in, PNG bytes out.
const path = require('path');
const { BrowserWindow } = require('electron');

let worker = null;
let ready = null;

function getWorker() {
  if (!worker || worker.isDestroyed()) {
    worker = new BrowserWindow({ show: false, width: 100, height: 100, webPreferences: { sandbox: true, backgroundThrottling: false } });
    ready = worker.loadFile(path.join(__dirname, '..', 'renderer', 'worker.html'));
  }
  return ready.then(() => worker);
}

async function call(fn, ...args) {
  const w = await getWorker();
  const out = await w.webContents.executeJavaScript(`window.CV.${fn}(...${JSON.stringify(args)})`);
  return out;
}

const b64 = (buf) => Buffer.from(buf).toString('base64');
const fromB64 = (s) => Buffer.from(s, 'base64');

/** Fills solid boxes (pixels) over a PNG. */
async function paintBoxes(png, boxes) {
  return fromB64(await call('paintBoxes', b64(png), boxes));
}

/**
 * Background, padding, rounded corners, shadow and scale for a window capture.
 * options: { background: 'transparent'|css colour, padding (px), shadow, scale (multiplier), rounded (px radius) }
 */
async function composeWindow(png, options) {
  return fromB64(await call('composeWindow', b64(png), options));
}

/** Puts a PNG on white (for OCR or an AI tool, which would read transparent as black). */
async function flattenOnWhite(png) {
  return fromB64(await call('flattenOnWhite', b64(png)));
}

/** Test helpers. */
async function solid(color, w, h) { return fromB64(await call('solid', color, w, h)); }
async function textImage(lines, w, h, size) { return fromB64(await call('textImage', lines, w, h, size)); }

function dispose() {
  if (worker && !worker.isDestroyed()) worker.destroy();
  worker = null;
}

module.exports = { paintBoxes, composeWindow, flattenOnWhite, solid, textImage, dispose };
