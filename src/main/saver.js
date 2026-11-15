'use strict';
const fs = require('fs');
const path = require('path');
const prefs = require('./prefs');

function timestampName(d = new Date()) {
  const p = (n) => String(n).padStart(2, '0');
  return `Screenshot ${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} at ${p(d.getHours())}.${p(d.getMinutes())}.${p(d.getSeconds())}`;
}

const RESERVED = /^(con|prn|aux|nul|com[1-9]|lpt[1-9])$/i;

/** Strips characters Windows doesn't allow in file names and keeps the name a sensible length. */
function sanitize(s) {
  let out = String(s || '').replace(/[\\/:?%*|"<>\u0000-\u001f]/g, ' ');
  out = out.split(/\s+/).filter(Boolean).join(' ');
  out = out.replace(/^[. -]+|[. -]+$/g, '');
  if (out.length > 70) out = out.slice(0, 70).trim();
  if (RESERVED.test(out)) out = `${out} file`;
  return out;
}

/** Writes a PNG into the save folder (and a category folder when sorting is on). Returns the final path. */
function write(png, name, category) {
  let dir = prefs.get('saveFolder');
  if (category && prefs.get('sortByCategory')) {
    const c = sanitize(category);
    if (c) dir = path.join(dir, c);
  }
  fs.mkdirSync(dir, { recursive: true });
  const base = sanitize(name) || timestampName();
  let file = path.join(dir, `${base}.png`);
  for (let n = 2; fs.existsSync(file); n++) file = path.join(dir, `${base} ${n}.png`);
  const tmp = file + '.tmp';
  fs.writeFileSync(tmp, png);
  fs.renameSync(tmp, file);
  return file;
}

module.exports = { write, sanitize, timestampName };
