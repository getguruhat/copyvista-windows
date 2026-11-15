'use strict';
// A named look for window captures, so every screenshot in a set of docs matches. Any field left out is left
// alone, and anything an AI tool passes explicitly to capture_window wins over the preset.
const fs = require('fs');
const path = require('path');
const prefs = require('./prefs');

const builtIn = {
  'docs-light': { background: '#f4f1ea', padding: 64, shadow: true },
  'docs-dark': { background: '#1a1b26', padding: 64, shadow: true },
};

const file = path.join(prefs.dataDir, 'presets.json');

function custom() {
  try { return JSON.parse(fs.readFileSync(file, 'utf8')) || {}; } catch { return {}; }
}

const all = () => ({ ...builtIn, ...custom() });

function key(name) {
  return String(name || '').toLowerCase().trim().replace(/ /g, '-').replace(/[^a-z0-9\-_]/g, '').slice(0, 32);
}

function find(name) {
  const k = key(name);
  const p = k && all()[k];
  return p ? { name: k, preset: p } : null;
}

const names = () => Object.keys(all()).sort();

function summary(p) {
  const parts = [];
  if (p.background != null) parts.push(`background ${p.background}`);
  if (p.padding != null) parts.push(`padding ${p.padding}`);
  if (p.shadow != null) parts.push(p.shadow ? 'shadow' : 'no shadow');
  if (p.scale != null) parts.push(`${p.scale}x`);
  if (p.redact && p.redact.length) parts.push(`redact ${p.redact.join('+')}`);
  return parts.length ? parts.join(', ') : '(no settings)';
}

function write(obj) {
  fs.mkdirSync(prefs.dataDir, { recursive: true });
  const sorted = Object.fromEntries(Object.keys(obj).sort().map((k) => [k, obj[k]]));
  fs.writeFileSync(file + '.tmp', JSON.stringify(sorted, null, 2));
  fs.renameSync(file + '.tmp', file);
}

function save(name, preset) {
  const k = key(name);
  if (!k) throw new Error('A preset name needs letters, digits, - or _ (up to 32 characters).');
  const saved = custom();
  saved[k] = preset;
  write(saved);
  return k;
}

/** Removes a saved preset. A built-in comes back if it had been replaced. False if nothing was saved under that name. */
function remove(name) {
  const k = key(name);
  const saved = custom();
  if (!(k in saved)) return false;
  delete saved[k];
  write(saved);
  return true;
}

/** Fills the keys the request left out from the named preset. Returns the preset that was applied. */
function apply(name, request) {
  const found = name && find(name);
  if (!found) return null;
  for (const k of ['background', 'padding', 'shadow', 'scale', 'redact']) {
    if (request[k] === undefined && found.preset[k] !== undefined) request[k] = found.preset[k];
  }
  return found;
}

const isBuiltIn = (k) => k in builtIn && !(k in custom());

module.exports = { builtIn, custom, all, find, names, save, remove, apply, key, summary, isBuiltIn };
