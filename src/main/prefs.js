'use strict';
// Everything the user can change, saved to %APPDATA%\CopyVista\prefs.json.
// The MCP process reads the same file without the app running, so every read goes to disk.
const fs = require('fs');
const os = require('os');
const path = require('path');
const { EventEmitter } = require('events');

const dataDir = path.join(process.env.APPDATA || path.join(os.homedir(), 'AppData', 'Roaming'), 'CopyVista');
const file = path.join(dataDir, 'prefs.json');

const defaults = {
  saveFolder: null,
  sortByCategory: true,
  useAI: true,
  copyOnSave: false,
  showMenuBarIcon: true, // "Show in system tray"
  mcpEnabled: true,
  windowCaptureEnabled: true,
  alwaysAllowedApps: [],
  hiddenToolbarItems: [],
  aspectRatio: 'custom',
  appearance: 'system',
  recentShots: [],
};

const events = new EventEmitter();

function read() {
  try {
    return { ...defaults, ...JSON.parse(fs.readFileSync(file, 'utf8')) };
  } catch {
    return { ...defaults };
  }
}

function write(all) {
  fs.mkdirSync(dataDir, { recursive: true });
  const tmp = file + '.tmp';
  fs.writeFileSync(tmp, JSON.stringify(all, null, 2));
  fs.renameSync(tmp, file);
}

function get(key) {
  const all = read();
  if (key === 'saveFolder') return all.saveFolder || defaultSaveFolder();
  return all[key];
}

function set(key, value) {
  const all = read();
  all[key] = value;
  write(all);
  events.emit('change', key, value);
}

function defaultSaveFolder() {
  return path.join(os.homedir(), 'Pictures', 'CopyVista');
}

/** "C:\Users\me\Pictures\CopyVista" shown as "~\Pictures\CopyVista". */
function folderDisplay() {
  const f = get('saveFolder');
  const home = os.homedir();
  return f.toLowerCase().startsWith(home.toLowerCase()) ? '~' + f.slice(home.length) : f;
}

const TOOLBAR_ITEMS = [
  { id: 'pointer', title: 'Pointer', group: 'tools', required: true },
  { id: 'rectangle', title: 'Rectangle', group: 'tools' },
  { id: 'ellipse', title: 'Ellipse', group: 'tools' },
  { id: 'arrow', title: 'Arrow', group: 'tools' },
  { id: 'line', title: 'Line', group: 'tools' },
  { id: 'pen', title: 'Pen', group: 'tools' },
  { id: 'marker', title: 'Marker', group: 'tools' },
  { id: 'magnifier', title: 'Magnifier', group: 'tools' },
  { id: 'pixelate', title: 'Pixelate', group: 'tools' },
  { id: 'text', title: 'Text', group: 'tools' },
  { id: 'color', title: 'Colours', group: 'tools' },
  { id: 'aspect', title: 'Aspect ratio', group: 'tools' },
  { id: 'undo', title: 'Undo', group: 'actions' },
  { id: 'cutOut', title: 'Cut out', group: 'actions' },
  { id: 'copy', title: 'Copy', group: 'actions' },
  { id: 'save', title: 'Save', group: 'actions' },
  { id: 'close', title: 'Close', group: 'actions' },
];

function addRecent(p) {
  const all = read();
  const list = (all.recentShots || []).filter((r) => r.path !== p);
  list.unshift({ path: p, date: new Date().toISOString() });
  all.recentShots = list.slice(0, 5);
  write(all);
  events.emit('change', 'recentShots', all.recentShots);
}

function recents() {
  const all = read();
  const kept = (all.recentShots || []).filter((r) => fs.existsSync(r.path));
  if (kept.length !== (all.recentShots || []).length) {
    all.recentShots = kept;
    write(all);
  }
  return kept;
}

module.exports = { dataDir, get, set, read, events, folderDisplay, defaultSaveFolder, TOOLBAR_ITEMS, addRecent, recents };
