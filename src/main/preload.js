'use strict';
const { contextBridge, ipcRenderer } = require('electron');

const SEND = new Set(['panel:height', 'settings:height', 'overlay:ready', 'overlay:began', 'overlay:done', 'overlay:aspect', 'toast:height', 'action']);
const INVOKE = new Set(['state', 'pref', 'action', 'overlay:pref']);
const ON = new Set(['state', 'overlay:init', 'overlay:reset', 'toast:show', 'settings:tab']);

contextBridge.exposeInMainWorld('cv', {
  send: (channel, ...args) => { if (SEND.has(channel)) ipcRenderer.send(channel, ...args); },
  invoke: (channel, ...args) => (INVOKE.has(channel) ? ipcRenderer.invoke(channel, ...args) : Promise.reject(new Error('blocked'))),
  on: (channel, cb) => { if (ON.has(channel)) ipcRenderer.on(channel, (_e, ...args) => cb(...args)); },
});
