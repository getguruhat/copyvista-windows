'use strict';
// Settings window: General, Saving, Toolbar, AI Tools, About. Mirrors the macOS Settings window.
const wrap = document.getElementById('wrap');
const TABS = ['General', 'Saving', 'Toolbar', 'AI Tools', 'About'];
const TOOLBAR_ICON = { pointer: 'pointer', rectangle: 'rect', ellipse: 'ellipse', arrow: 'arrow', line: 'line', pen: 'pen', marker: 'marker',
  magnifier: 'magnifier', pixelate: 'pixelate', text: 'text', color: 'palette', aspect: 'aspect', undo: 'undo', cutOut: 'wand', copy: 'copy', save: 'save', close: 'close' };
let state = null;
let tab = 'General';
let copied = null;

const toggleCard = (id, title, note, on, problem) => `<div class="card">
  <div class="row"><div class="grow"><div class="title">${esc(title)}</div><div class="note">${esc(note)}</div></div>${switchHtml(id, on, title)}</div>
  ${problem ? `<div class="problem">${esc(problem)}</div>` : ''}</div>`;

function general(s) {
  return `<div class="page">
    ${toggleCard('showMenuBarIcon', 'Show in system tray', s.prefs.showMenuBarIcon ? 'Click the icon to open the panel.'
      : `Off: open CopyVista from the Start menu to show its panel. ${s.hotkeyText} still captures.`, s.prefs.showMenuBarIcon)}
    ${toggleCard('launchAtLogin', 'Open CopyVista at login', `Capture with ${s.hotkeyText} any time.`, s.launchAtLogin)}
    <div class="card">
      <div class="row"><span class="dot" style="background:var(--green)"></span><span class="title grow">Screen capture</span>
        <span class="status" style="color:var(--green)">Ready</span></div>
      <div class="note">Windows doesn't ask for permission to capture the screen. Nothing leaves your PC.</div>
    </div>
    <div class="card line"><span class="title grow">Appearance</span>
      <div class="seg">${['system', 'light', 'dark'].map((a) => `<button class="tint ${s.prefs.appearance === a ? '' : 'secondary'}" data-appearance="${a}">${a[0].toUpperCase() + a.slice(1)}</button>`).join('')}</div>
    </div>
  </div>`;
}

function saving(s) {
  return `<div class="page">
    ${toggleCard('useAI', 'Name files by what they show', s.ocr.text, s.prefs.useAI)}
    ${toggleCard('sortByCategory', 'Sort into folders by category', 'Code, Web, Chat, Documents and so on, one folder each.', s.prefs.sortByCategory)}
    ${toggleCard('copyOnSave', 'Also copy when saving', 'Puts the image on the clipboard every time you Save.', s.prefs.copyOnSave)}
    <div class="card">
      <div class="title">Save folder</div>
      <div class="note" style="white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${esc(s.folderDisplay)}</div>
      <div class="btns"><button class="tint" data-action="chooseFolder">Choose…</button><button class="tint" data-action="openFolder">Open</button></div>
    </div>
  </div>`;
}

function itemCard(title, items) {
  const half = Math.ceil(items.length / 2);
  const col = (list) => `<div>${list.map((it) => {
    const on = it.required || !s_hidden().includes(it.id);
    return `<button class="item ${it.required ? 'disabled' : ''}" data-toolbar="${it.id}" ${it.required ? 'disabled' : ''} title="${it.required ? 'Always shown' : esc(it.title)}">
      <span class="check ${on ? 'on' : ''} ${it.required ? 'disabled' : ''}">${on ? icon('check', 11) : ''}</span>${icon(TOOLBAR_ICON[it.id])}<span>${esc(it.title)}</span></button>`;
  }).join('')}</div>`;
  return `<div class="card"><div class="title">${esc(title)}</div><div class="cols">${col(items.slice(0, half))}${col(items.slice(half))}</div></div>`;
}
const s_hidden = () => state.prefs.hiddenToolbarItems || [];

function toolbar(s) {
  return `<div class="page">
    ${itemCard('Drawing tools', s.toolbarItems.filter((i) => i.group === 'tools'))}
    ${itemCard('Actions', s.toolbarItems.filter((i) => i.group === 'actions'))}
    <div class="foot"><span class="note">Changes apply the next time you capture.</span><button class="tint" data-action="showAllTools">Show all</button></div>
  </div>`;
}

function aiTools(s) {
  const claude = `claude mcp add --scope user copyvista -- cmd /c "${s.exePath}"`;
  const codex = `codex mcp add copyvista -- cmd /c "${s.exePath}"`;
  s.commands = { claude, codex };
  return `<div class="page">
    <div class="card">
      <div class="row"><div class="grow"><div class="title">Let AI tools see my screenshots</div>
        <div class="note">Claude Code, Codex and other MCP apps can search your screenshots by what they show and look at them. They can also ask you for one; you pick the area and can cancel.</div></div>
        ${switchHtml('mcpEnabled', s.prefs.mcpEnabled, 'Let AI tools see my screenshots')}</div>
      <div class="note">Copy the command and paste it in a terminal once. The switch is on by default; turn it off any time.</div>
      <div class="btns">
        <button class="tint" data-copy="claude">${copied === 'claude' ? 'Copied ✓' : 'Copy for Claude Code'}</button>
        <button class="tint" data-copy="codex">${copied === 'codex' ? 'Copied ✓' : 'Copy for Codex'}</button>
      </div>
    </div>
    <div class="card">
      <div class="row"><div class="grow"><div class="title">Let AI tools capture app windows</div>
        <div class="note">An AI tool can ask for a clean screenshot of one app's window, with no desktop or cursor, for a website or docs. You are asked before each app unless you choose Always allow.</div></div>
        ${switchHtml('windowCaptureEnabled', s.prefs.windowCaptureEnabled, 'Let AI tools capture app windows')}</div>
      ${s.prefs.alwaysAllowedApps.length ? `<div class="allowed">Always allowed</div>${s.prefs.alwaysAllowedApps.map((a, i) =>
        `<div class="allowed-row"><span>${esc(a)}</span><button class="tint red" data-remove="${i}">Remove</button></div>`).join('')}` : ''}
    </div>
    <div class="card"><div class="title">What AI tools can do</div>
      <div class="note">Search your screenshots by name, app, folder and the text in them, look at one, or ask you for a new one. They only see screenshots CopyVista saved, never other files, and never capture on their own.</div></div>
  </div>`;
}

function about(s) {
  return `<div class="page">
    <div class="card about"><img src="CopyVistaIcon.png" alt="">
      <h1>CopyVista</h1><div class="tag">Capture it. Mark it up. Find it later.</div>
      <div class="note" style="font-size:12px">Version ${esc(s.version)} · Part of GuruHat</div>
      ${s.update ? `<a data-action="openUpdate">Download CopyVista ${esc(s.update.version)} ›</a>` : ''}</div>
    <div class="card"><div class="title">Free and private</div>
      <div class="note">Free and open source (MIT). Screenshots are read and named on this PC by Windows' built-in text recognition. No accounts, no cloud, no analytics.</div></div>
    <div class="card line"><div class="grow"><div class="title">Support CopyVista</div><div class="note">Donations keep GuruHat apps free. Thank you!</div></div>
      <a class="link" data-url="https://www.paypal.com/donate/?hosted_button_id=FHGYWD46722JS" style="display:flex;gap:5px;align-items:center">${icon('heart', 13)}Donate</a></div>
  </div>`;
}

function render() {
  const s = state;
  const body = { General: general, Saving: saving, Toolbar: toolbar, 'AI Tools': aiTools, About: about }[tab](s);
  wrap.innerHTML = `<div class="tabs">${TABS.map((t) => `<button class="${t === tab ? 'sel' : ''}" data-tab="${t}">${t}</button>`).join('')}</div>${body}`;
  requestAnimationFrame(() => cv.send('settings:height', wrap.offsetHeight));
}

document.addEventListener('click', (e) => {
  const t = (sel) => e.target.closest(sel);
  let el;
  if ((el = t('[data-tab]'))) { tab = el.dataset.tab; render(); return; }
  if ((el = t('[data-switch]'))) {
    const id = el.dataset.switch;
    const cur = id === 'launchAtLogin' ? state.launchAtLogin : state.prefs[id];
    cv.invoke('pref', id, !cur); return;
  }
  if ((el = t('[data-appearance]'))) { cv.invoke('pref', 'appearance', el.dataset.appearance); return; }
  if ((el = t('[data-toolbar]'))) {
    const id = el.dataset.toolbar;
    const hidden = new Set(s_hidden());
    hidden.has(id) ? hidden.delete(id) : hidden.add(id);
    cv.invoke('pref', 'hiddenToolbarItems', [...hidden]); return;
  }
  if ((el = t('[data-copy]'))) {
    const which = el.dataset.copy;
    cv.invoke('action', 'copyText', state.commands[which]);
    copied = which; render();
    setTimeout(() => { if (copied === which) { copied = null; render(); } }, 2000); return;
  }
  if ((el = t('[data-remove]'))) {
    const list = [...state.prefs.alwaysAllowedApps]; list.splice(Number(el.dataset.remove), 1);
    cv.invoke('pref', 'alwaysAllowedApps', list); return;
  }
  if ((el = t('[data-url]'))) { cv.invoke('action', 'openExternal', el.dataset.url); return; }
  if ((el = t('[data-action]'))) cv.invoke('action', el.dataset.action);
});

cv.on('settings:tab', (name) => { if (TABS.includes(name)) { tab = name; if (state) render(); } });
cv.on('state', (s) => { state = s; render(); });
cv.invoke('state').then((s) => { state = s; render(); });
