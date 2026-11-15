'use strict';
// How the MCP process and the running app hand a "please take a screenshot" request to each other:
// a small JSON file per request in %APPDATA%\CopyVista\requests, which the app watches.
const fs = require('fs');
const path = require('path');
const prefs = require('./prefs');

const folder = path.join(prefs.dataDir, 'requests');
const pidFile = path.join(prefs.dataDir, 'app.pid');

const requestPath = (id) => path.join(folder, `${id}.request.json`);
const responsePath = (id) => path.join(folder, `${id}.response.json`);

function writeJson(file, obj) {
  fs.mkdirSync(folder, { recursive: true });
  fs.writeFileSync(file + '.tmp', JSON.stringify(obj));
  fs.renameSync(file + '.tmp', file);
}

const readJson = (file) => { try { return JSON.parse(fs.readFileSync(file, 'utf8')); } catch { return null; } };

const writeRequest = (id, obj) => writeJson(requestPath(id), obj);
const readRequest = (id) => readJson(requestPath(id));
const writeResponse = (id, obj) => writeJson(responsePath(id), obj);
const readResponse = (id) => readJson(responsePath(id));
const requestExists = (id) => fs.existsSync(requestPath(id));

function cleanup(id) {
  fs.rm(requestPath(id), { force: true }, () => {});
  fs.rm(responsePath(id), { force: true }, () => {});
}

/** Pending request ids (no response yet), oldest first. Stale ones (older than 5 minutes) are ignored. */
function pending() {
  let names;
  try { names = fs.readdirSync(folder); } catch { return []; }
  return names
    .filter((n) => n.endsWith('.request.json'))
    .map((n) => n.slice(0, -'.request.json'.length))
    .filter((id) => !fs.existsSync(responsePath(id)))
    .filter((id) => { try { return Date.now() - fs.statSync(requestPath(id)).mtimeMs < 300000; } catch { return false; } })
    .sort();
}

module.exports = { folder, pidFile, writeRequest, readRequest, writeResponse, readResponse, requestExists, cleanup, pending };
