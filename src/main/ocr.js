'use strict';
// Text recognition with Windows' own on-device OCR, through a small PowerShell script.
const fs = require('fs');
const os = require('os');
const path = require('path');
const { execFile } = require('child_process');

const script = (name) => path.join(__dirname, name);

function powershell(file, args, { timeout = 60000 } = {}) {
  return new Promise((resolve, reject) => {
    execFile('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', file, ...args],
      { timeout, windowsHide: true, maxBuffer: 64 * 1024 * 1024, encoding: 'utf8' },
      (err, stdout, stderr) => {
        if (err) return reject(new Error((stderr || err.message).toString().trim().split('\n')[0]));
        resolve(stdout.trim());
      });
  });
}

let tmpCounter = 0;
function tempFile(ext) {
  return path.join(os.tmpdir(), `copyvista-${process.pid}-${Date.now()}-${tmpCounter++}.${ext}`);
}

/** What Windows OCR finds in a PNG: lines with word boxes (pixels). Never throws; empty on failure. */
async function recognizeFile(pngPath) {
  try {
    const out = await powershell(script('ocr.ps1'), ['-Path', pngPath]);
    const data = JSON.parse(out);
    // PowerShell collapses one-element arrays in some versions.
    const lines = (Array.isArray(data.lines) ? data.lines : data.lines ? [data.lines] : []).map((l) => ({
      text: l.text,
      words: Array.isArray(l.words) ? l.words : l.words ? [l.words] : [],
    }));
    return { lines, width: data.width, height: data.height, lang: data.lang, error: null };
  } catch (e) {
    return { lines: [], width: 0, height: 0, lang: null, error: e.message };
  }
}

/** OCR for PNG bytes. */
async function recognize(png) {
  const f = tempFile('png');
  fs.writeFileSync(f, png);
  try {
    return await recognizeFile(f);
  } finally {
    fs.rm(f, () => {});
  }
}

const textOf = (result) => result.lines.map((l) => l.text).join('\n').slice(0, 4000);

let statusPromise = null;
/** One line for the settings UI: is Windows text recognition available? */
function status() {
  statusPromise ??= powershell(script('ocr.ps1'), ['-Check'], { timeout: 20000 })
    .then((out) => {
      const d = JSON.parse(out);
      return d.ok ? { ok: true, text: 'Windows text recognition ready' }
        : { ok: false, text: 'No Windows OCR language installed - using file names from the app only' };
    })
    .catch(() => ({ ok: false, text: 'Windows text recognition unavailable - using the app name' }));
  return statusPromise;
}

module.exports = { recognize, recognizeFile, textOf, status, powershell, tempFile, script };
