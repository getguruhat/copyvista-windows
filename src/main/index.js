'use strict';
// A JSON index of saved screenshots in %APPDATA%\CopyVista\index.json. The app adds to it on every save;
// `CopyVista.exe --mcp` reads it (and catches up on screenshots that were never indexed) without the app running.
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');
const prefs = require('./prefs');
const ocr = require('./ocr');

const file = path.join(prefs.dataDir, 'index.json');

function load() {
  try {
    const v = JSON.parse(fs.readFileSync(file, 'utf8'));
    return Array.isArray(v) ? v : [];
  } catch {
    return [];
  }
}

function save(entries) {
  fs.mkdirSync(prefs.dataDir, { recursive: true });
  const tmp = file + '.tmp';
  fs.writeFileSync(tmp, JSON.stringify(entries));
  fs.renameSync(tmp, file);
}

const newId = () => crypto.randomBytes(4).toString('hex');

function add({ filePath, name, category, app, width, height, text, labels = [] }) {
  const entries = load().filter((e) => e.path !== filePath);
  const entry = { id: newId(), path: filePath, name, category: category || '', app: app || null, date: new Date().toISOString(),
    width, height, text: text || '', labels };
  entries.push(entry);
  save(entries);
  return entry;
}

function pngSize(buf) {
  return buf.length > 24 && buf.toString('ascii', 1, 4) === 'PNG' ? { width: buf.readUInt32BE(16), height: buf.readUInt32BE(20) } : { width: 0, height: 0 };
}

function* walk(dir) {
  let items;
  try { items = fs.readdirSync(dir, { withFileTypes: true }); } catch { return; }
  for (const it of items) {
    if (it.name.startsWith('.')) continue;
    const p = path.join(dir, it.name);
    if (it.isDirectory()) yield* walk(p);
    else if (it.isFile() && it.name.toLowerCase().endsWith('.png')) yield p;
  }
}

/** Drops entries whose files are gone and reads screenshots in the save folder that were never indexed (at most `limit` per call). */
async function sync(saveFolder, limit = 25) {
  let entries = load();
  let changed = false;
  const before = entries.length;
  entries = entries.filter((e) => fs.existsSync(e.path));
  if (entries.length !== before) changed = true;
  const known = new Set(entries.map((e) => e.path.toLowerCase()));
  let added = 0;
  for (const p of walk(saveFolder)) {
    if (known.has(p.toLowerCase())) continue;
    if (added >= limit) break;
    const buf = fs.readFileSync(p);
    const size = pngSize(buf);
    const reading = await ocr.recognizeFile(p);
    const parent = path.dirname(p);
    entries.push({
      id: newId(), path: p, name: path.basename(p, '.png'),
      category: path.resolve(parent).toLowerCase() === path.resolve(saveFolder).toLowerCase() ? '' : path.basename(parent),
      app: null, date: fs.statSync(p).birthtime.toISOString(), width: size.width, height: size.height,
      text: ocr.textOf(reading), labels: [],
    });
    added++;
    changed = true;
  }
  if (changed) save(entries);
  return entries;
}

const words = (q) => String(q || '').toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean);

function snippet(text, ws) {
  if (!ws.length) return null;
  const i = text.toLowerCase().indexOf(ws[0]);
  if (i < 0) return null;
  return text.slice(Math.max(0, i - 40), Math.min(text.length, i + ws[0].length + 80)).replace(/\n/g, ' ');
}

/** Every word of the query must appear in the name, folder, app, objects or text. Empty query = newest. */
function search(entries, { query = '', app, category, days, limit = 10 } = {}) {
  const ws = words(query);
  const cutoff = days ? Date.now() - days * 86400000 : null;
  const hits = [];
  for (const e of entries) {
    if (app && !(e.app || '').toLowerCase().includes(String(app).toLowerCase())) continue;
    if (category && !(e.category || '').toLowerCase().includes(String(category).toLowerCase())) continue;
    if (cutoff && new Date(e.date).getTime() < cutoff) continue;
    const name = e.name.toLowerCase();
    const meta = `${e.category} ${e.app || ''} ${(e.labels || []).join(' ')}`.toLowerCase();
    const text = (e.text || '').toLowerCase();
    let score = 0;
    let matched = true;
    for (const w of ws) {
      let s = 0;
      if (name.includes(w)) s += 5;
      if (meta.includes(w)) s += 3;
      if (text.includes(w)) s += 1;
      if (!s) { matched = false; break; }
      score += s;
    }
    if (matched) hits.push({ entry: e, score, snippet: snippet(e.text || '', ws) });
  }
  hits.sort((a, b) => (a.score !== b.score ? b.score - a.score : new Date(b.entry.date) - new Date(a.entry.date)));
  return hits.slice(0, limit);
}

module.exports = { load, save, add, sync, search, file };
