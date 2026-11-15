'use strict';
// The tray panel: Capture Area, the two quick switches, recent screenshots. Mirrors the macOS menu panel.
const root = document.getElementById('panel');
let state = null;

function toggle(id, title, note, on) {
  return `<div class="toggle-row">
    <div class="grow"><div class="title">${esc(title)}</div><div class="note">${esc(note)}</div></div>
    ${switchHtml(id, on, title)}
  </div>`;
}

function recent(items, folder) {
  if (!items.length) {
    return `<div class="card empty">
      <div class="badge">${icon('photo', 18)}</div>
      <div><div class="big">No screenshots yet</div>
      <div class="note" style="font-size:12px">Press ${esc(state.hotkeyText)}, drag over anything, draw on it, then Save.</div></div>
    </div>`;
  }
  return `<div class="card">
    <div class="recent-head"><span>Recent</span><button class="tint" data-action="openFolder">Open folder</button></div>
    ${items.map((r, i) => {
      const name = r.path.split('\\').pop().replace(/\.png$/i, '');
      const parts = r.path.split('\\');
      const where = parts[parts.length - 2] || '';
      return `<button class="item" data-show="${i}" title="Show in File Explorer">
        <div class="thumb"><img src="${fileUrl(r.path)}" alt=""></div>
        <div class="grow"><div class="t">${esc(name)}</div><div class="note">${esc(where)} · ${esc(relTime(r.date))}</div></div>
        <span class="arrow">${icon('arrowUpRight')}</span>
      </button>`;
    }).join('')}
  </div>`;
}

function render() {
  const s = state;
  root.innerHTML = `
    <div class="header">
      <div class="brand">${icon('camera')}<span class="name">CopyVista</span><span class="keys">${esc(s.hotkeyText)}</span></div>
      <button class="circle" data-action="settings" title="Settings and About" aria-label="Settings">${icon('gear')}</button>
      <button class="circle" data-action="quit" title="Quit CopyVista" aria-label="Quit CopyVista">${icon('power')}</button>
    </div>
    <div class="card capture">
      <button class="pill" data-action="capture">${icon('viewfinder', 16)}<span>Capture Area</span></button>
      ${toggle('useAI', 'Name files by what they show', s.ocr.text, s.prefs.useAI)}
      ${toggle('sortByCategory', 'Sort into folders by category', `In ${s.folderDisplay}`, s.prefs.sortByCategory)}
    </div>
    ${recent(s.recents, s.folderDisplay)}
    ${s.update ? `<div class="card"><button class="update" data-action="openUpdate">${icon('download')}<span class="grow">CopyVista ${esc(s.update.version)} is available</span>${icon('chevronRight')}</button></div>` : ''}`;
  requestAnimationFrame(() => cv.send('panel:height', document.getElementById('panel').offsetHeight + 24));
}

document.addEventListener('click', (e) => {
  const sw = e.target.closest('[data-switch]');
  if (sw) { cv.invoke('pref', sw.dataset.switch, !state.prefs[sw.dataset.switch]); return; }
  const act = e.target.closest('[data-action]');
  if (act) { cv.invoke('action', act.dataset.action); return; }
  const show = e.target.closest('[data-show]');
  if (show) cv.invoke('action', 'showFile', state.recents[Number(show.dataset.show)].path);
});

document.addEventListener('keydown', (e) => { if (e.key === 'Escape') cv.invoke('action', 'hidePanel'); });

cv.on('state', (s) => { state = s; render(); });
cv.invoke('state').then((s) => { state = s; render(); });
