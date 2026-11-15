'use strict';
// The capture overlay: a frozen snapshot of one display with a selection rectangle, annotation canvas and toolbars.
// Ported from OverlayView.swift and ToolbarView.swift.
const canvas = document.getElementById('c');
const g = canvas.getContext('2d');
const $ = (id) => document.getElementById(id);

const PALETTE = ['#ff3b30', '#ff9500', '#ffcc00', '#34c759', '#007aff', '#af52de', '#000000', '#ffffff'];
const ASPECTS = [
  { id: 'custom', title: 'Custom', ratio: null }, { id: 'square', title: '1:1', ratio: 1 }, { id: 'portrait45', title: '4:5', ratio: 4 / 5 },
  { id: 'portrait34', title: '3:4', ratio: 3 / 4 }, { id: 'story', title: '9:16', ratio: 9 / 16 }, { id: 'landscape', title: '16:9', ratio: 16 / 9 },
];
const TOOL_DEFS = [
  { tool: 'move', item: 'pointer', icon: 'pointer', title: 'Move / resize selection' },
  { tool: 'rect', item: 'rectangle', icon: 'rect', title: 'Rectangle' },
  { tool: 'ellipse', item: 'ellipse', icon: 'ellipse', title: 'Ellipse' },
  { tool: 'arrow', item: 'arrow', icon: 'arrow', title: 'Arrow' },
  { tool: 'line', item: 'line', icon: 'line', title: 'Line' },
  { tool: 'pen', item: 'pen', icon: 'pen', title: 'Pen' },
  { tool: 'marker', item: 'marker', icon: 'marker', title: 'Marker' },
  { tool: 'magnifier', item: 'magnifier', icon: 'magnifier', title: 'Magnifier: zoom in on a detail' },
  { tool: 'pixelate', item: 'pixelate', icon: 'pixelate', title: 'Pixelate: hide passwords, keys or faces' },
  { tool: 'text', item: 'text', icon: 'text', title: 'Text' },
];

const S = {
  img: null, scale: 1, cssW: 0, cssH: 0,
  phase: 'idle', // idle | selecting | editing
  sel: { x: 0, y: 0, w: 0, h: 0 },
  tool: 'move', color: PALETTE[0], width: 4, zoom: 2,
  aspect: 'custom', hidden: [], hint: 'Drag to select an area  ·  Esc to cancel', quiet: false,
  annotations: [], current: null, drag: null,
  cutout: null, cutoutRect: null, busy: false, notice: null,
  widthHUD: null, paletteOpen: false, aspectOpen: false, text: null,
};

const shown = (item) => item === 'pointer' || !S.hidden.includes(item);
const aspectRatio = () => (ASPECTS.find((a) => a.id === S.aspect) || ASPECTS[0]).ratio;
const aspectTitle = () => (ASPECTS.find((a) => a.id === S.aspect) || ASPECTS[0]).title;
const clamp = (v, lo, hi) => Math.min(Math.max(v, lo), hi);

// ------------------------------------------------------------------ init

cv.on('overlay:init', async (m) => {
  S.cssW = m.cssWidth; S.cssH = m.cssHeight;
  S.hidden = m.hidden || [];
  S.aspect = shown('aspect') ? (m.aspect || 'custom') : 'custom';
  if (m.hint) S.hint = m.hint;
  S.img = await loadImage(m.image);
  S.scale = S.img.naturalWidth / S.cssW;
  resize();
  buildToolbars();
  hideToolbars();
  draw();
  cv.send('overlay:ready');
});

cv.on('overlay:reset', () => { S.phase = 'idle'; S.quiet = true; S.annotations = []; S.cutout = null; hideToolbars(); draw(); });

function loadImage(src) {
  return new Promise((res, rej) => { const i = new Image(); i.onload = () => res(i); i.onerror = rej; i.src = src; });
}

function resize() {
  const dpr = window.devicePixelRatio || 1;
  canvas.width = Math.round(S.cssW * dpr); canvas.height = Math.round(S.cssH * dpr);
  canvas.style.width = S.cssW + 'px'; canvas.style.height = S.cssH + 'px';
  g.setTransform(dpr, 0, 0, dpr, 0, 0);
}
window.addEventListener('resize', () => { if (S.img) { resize(); draw(); } });

// ------------------------------------------------------------------ drawing

function pill(text, cx, cy) {
  g.save();
  g.font = '500 12px "Segoe UI Variable Text","Segoe UI",sans-serif';
  const w = g.measureText(text).width + 16, h = 20;
  g.fillStyle = 'rgba(0,0,0,0.7)';
  g.beginPath(); g.roundRect(cx - w / 2, cy - h / 2, w, h, h / 2); g.fill();
  g.fillStyle = '#fff'; g.textBaseline = 'middle'; g.textAlign = 'center';
  g.fillText(text, cx, cy + 0.5);
  g.restore();
}

function checker(r) {
  g.save();
  g.beginPath(); g.rect(r.x, r.y, r.w, r.h); g.clip();
  g.fillStyle = '#fff'; g.fillRect(r.x, r.y, r.w, r.h);
  g.fillStyle = '#dbdbdb';
  const size = 10;
  for (let row = 0, y = r.y; y < r.y + r.h; y += size, row++) {
    for (let x = r.x + (row % 2 ? size : 0); x < r.x + r.w; x += size * 2) g.fillRect(x, y, size, size);
  }
  g.restore();
}

const HANDLES = ['tl', 't', 'tr', 'r', 'br', 'b', 'bl', 'l'];
function handlePoint(h, r) {
  const x = h.includes('l') ? r.x : h.includes('r') ? r.x + r.w : r.x + r.w / 2;
  const y = h.includes('t') ? r.y : h.includes('b') ? r.y + r.h : r.y + r.h / 2;
  return { x, y };
}
const movesLeft = (h) => h.includes('l'), movesRight = (h) => h.includes('r');
const movesTop = (h) => h === 'tl' || h === 't' || h === 'tr', movesBottom = (h) => h === 'bl' || h === 'b' || h === 'br';

function draw() {
  if (!S.img) return;
  g.clearRect(0, 0, S.cssW, S.cssH);
  g.drawImage(S.img, 0, 0, S.cssW, S.cssH);
  if (S.phase === 'idle') {
    g.fillStyle = 'rgba(0,0,0,0.25)'; g.fillRect(0, 0, S.cssW, S.cssH);
    if (!S.quiet) pill(aspectRatio() ? `${S.hint}  ·  ${aspectTitle()} locked` : S.hint, S.cssW / 2, 60);
    return;
  }
  const r = S.sel;
  g.fillStyle = 'rgba(0,0,0,0.5)';
  g.beginPath(); g.rect(0, 0, S.cssW, S.cssH); g.rect(r.x, r.y, r.w, r.h); g.fill('evenodd');

  if (S.cutout) {
    g.save(); g.beginPath(); g.rect(r.x, r.y, r.w, r.h); g.clip();
    checker(r);
    g.drawImage(S.cutout, S.cutoutRect.x, S.cutoutRect.y, S.cutoutRect.w, S.cutoutRect.h);
    g.restore();
  }

  g.save(); g.beginPath(); g.rect(r.x, r.y, r.w, r.h); g.clip();
  S.annotations.forEach((a) => Annotate.draw(g, a, S.img));
  if (S.current) {
    Annotate.draw(g, S.current, S.img);
    if (S.current.kind === 'magnifier' || S.current.kind === 'pixelate') {
      const o = Annotate.rectOf(S.current);
      g.setLineDash([5, 4]); g.lineWidth = 1.5; g.strokeStyle = '#fff'; g.strokeRect(o.x, o.y, o.w, o.h);
    }
  }
  g.restore();

  g.strokeStyle = '#4099ff'; g.lineWidth = 1;
  g.strokeRect(r.x - 0.5, r.y - 0.5, r.w + 1, r.h + 1);
  for (const h of HANDLES) {
    const p = handlePoint(h, r);
    g.fillStyle = '#fff'; g.fillRect(p.x - 3.5, p.y - 3.5, 7, 7);
    g.strokeRect(p.x - 3.5, p.y - 3.5, 7, 7);
  }
  if (S.notice) pill(S.notice, r.x + r.w / 2, r.y + r.h / 2);
  if (S.widthHUD) {
    const p = S.widthHUD;
    g.fillStyle = 'rgba(0,0,0,0.65)'; g.beginPath(); g.arc(p.x, p.y, 26, 0, Math.PI * 2); g.fill();
    const d = Math.max(S.width, 2);
    g.fillStyle = S.color; g.beginPath(); g.arc(p.x, p.y, d / 2, 0, Math.PI * 2); g.fill();
    pill(String(S.width), p.x, p.y + 42);
  }
  let label = `${Math.round(r.w * S.scale)} × ${Math.round(r.h * S.scale)}`;
  if (aspectRatio()) label += `  ·  ${aspectTitle()}`;
  pill(label, r.x + 40 + label.length * 2, r.y > 34 ? r.y - 16 : r.y + 16);
}

// ------------------------------------------------------------------ toolbars

function chip(ic, tip, onClick, { title = '', cls = '', w } = {}) {
  const b = document.createElement('button');
  b.className = 'chip ' + cls;
  b.title = tip;
  b.innerHTML = (ic ? icon(ic) : '') + (title ? `<span>${title}</span>` : '');
  if (w) b.style.width = w + 'px';
  b.addEventListener('mousedown', (e) => e.stopPropagation());
  b.addEventListener('click', (e) => { e.stopPropagation(); onClick(e); });
  return b;
}

const els = {};
function buildToolbars() {
  const tools = $('tools'), colors = $('colors'), actions = $('actions'), zoom = $('zoom'), aspect = $('aspect');
  [tools, colors, actions, zoom, aspect].forEach((c) => { c.innerHTML = ''; c.addEventListener('mousedown', (e) => e.stopPropagation()); });
  els.tool = {};
  for (const d of TOOL_DEFS) {
    if (!shown(d.item)) continue;
    const b = chip(d.icon, d.title, () => setTool(d.tool), { w: 29 });
    els.tool[d.tool] = b; tools.appendChild(b);
  }
  if (shown('color')) {
    const b = document.createElement('button');
    b.className = 'swatch has-more'; b.title = 'Colour'; b.style.width = '29px'; b.style.height = '30px';
    b.innerHTML = '<i></i>';
    b.addEventListener('click', (e) => { e.stopPropagation(); S.aspectOpen = false; S.paletteOpen = !S.paletteOpen; syncToolbars(); });
    els.colorBtn = b; tools.appendChild(b);
  }
  if (shown('aspect')) {
    els.aspectBtn = chip('aspect', 'Aspect ratio for Instagram, X… (scroll to resize)', () => { S.paletteOpen = false; S.aspectOpen = !S.aspectOpen; syncToolbars(); }, { w: 29 });
    tools.appendChild(els.aspectBtn);
    els.aspect = {};
    for (const a of ASPECTS) {
      const b = chip(null, a.id === 'custom' ? 'Free-form selection' : `Lock the selection to ${a.title}; scroll to resize`, () => { S.aspectOpen = false; setAspect(a.id); }, { title: a.title, cls: 'wide sm' });
      els.aspect[a.id] = b; aspect.appendChild(b);
    }
  }
  els.swatches = PALETTE.map((c) => {
    const s = document.createElement('button');
    s.className = 'swatch'; s.title = 'Colour'; s.innerHTML = `<i style="background:${c}"></i>`; s.dataset.color = c;
    s.addEventListener('click', (e) => { e.stopPropagation(); S.color = c; S.paletteOpen = false; if (S.text) S.text.input.style.color = c; syncToolbars(); });
    colors.appendChild(s); return s;
  });
  if (shown('magnifier')) {
    zoom.innerHTML = icon('magnifier').replace('class="i"', 'class="i lead"');
    zoom.appendChild(chip('minus', 'Less zoom', () => stepZoom(-0.5), { cls: 'sm', w: 26 }));
    const label = document.createElement('div'); label.id = 'zlabel'; zoom.appendChild(label); els.zlabel = label;
    zoom.appendChild(chip('plus', 'More zoom', () => stepZoom(0.5), { cls: 'sm', w: 26 }));
  }
  els.actionCount = 0;
  const add = (node) => { if (actions.children.length) { const sep = document.createElement('div'); sep.className = 'sep'; actions.appendChild(sep); } actions.appendChild(node); els.actionCount++; };
  if (shown('undo')) add(chip('undo', 'Undo (Ctrl+Z)', undo, { cls: 'sm', w: 29 }));
  if (shown('cutOut')) { els.cutBtn = chip('wand', 'Remove the background around the main subject', toggleCutout, { title: 'Cut out', cls: 'sm', w: 96 }); add(els.cutBtn); }
  if (shown('copy')) add(chip('copy', 'Copy to clipboard (Ctrl+C)', () => finish('copy'), { title: 'Copy', cls: 'sm tint', w: 72 }));
  if (shown('save')) add(chip('save', 'Save with a name from what is in it (Ctrl+S)', () => finish('save'), { title: 'Save', cls: 'sm solid', w: 72 }));
  if (shown('close')) add(chip('close', 'Close (Esc)', () => finish('cancel'), { cls: 'sm', w: 29 }));
}

function hideToolbars() { ['tools', 'colors', 'aspect', 'zoom', 'actions'].forEach((id) => $(id).classList.remove('show')); }

function syncToolbars() {
  if (S.phase !== 'editing') { hideToolbars(); return; }
  $('tools').classList.add('show');
  $('actions').classList.toggle('show', els.actionCount > 0);
  $('colors').classList.toggle('show', !!els.colorBtn && S.paletteOpen);
  $('aspect').classList.toggle('show', !!els.aspectBtn && S.aspectOpen);
  $('zoom').classList.toggle('show', !!els.tool.magnifier && S.tool === 'magnifier' && !S.paletteOpen && !S.aspectOpen);
  for (const [t, b] of Object.entries(els.tool)) b.classList.toggle('on', t === S.tool);
  if (els.colorBtn) els.colorBtn.firstChild.style.background = S.color;
  els.swatches.forEach((s) => s.classList.toggle('pick', s.dataset.color === S.color));
  if (els.cutBtn) els.cutBtn.classList.toggle('on', !!S.cutout);
  if (els.zlabel) els.zlabel.textContent = S.zoom.toFixed(1) + 'x';
  if (els.aspectBtn) els.aspectBtn.classList.toggle('on', S.aspect !== 'custom');
  for (const [id, b] of Object.entries(els.aspect || {})) b.classList.toggle('on', id === S.aspect);
  positionToolbars();
}

// Tools in a column beside the selection, colours beside them, actions under the selection.
function positionToolbars() {
  if (S.phase !== 'editing') return;
  const sel = S.sel, margin = 8, edge = 4;
  const size = (el) => ({ w: el.offsetWidth, h: el.offsetHeight });
  const place = (el, x, y) => { el.style.left = Math.round(x) + 'px'; el.style.top = Math.round(y) + 'px'; };
  const actions = $('actions'), tools = $('tools');
  const a = size(actions);
  const hasActions = actions.classList.contains('show');
  let ay = sel.y + sel.h + margin;
  if (ay + a.h > S.cssH - edge) { ay = sel.y - a.h - margin; if (ay < edge) ay = Math.max(edge, sel.y + sel.h - a.h - margin); }
  const ax = clamp(sel.x + sel.w - a.w, margin, S.cssW - a.w - margin);
  if (hasActions) place(actions, ax, ay);

  const t = size(tools);
  let tx = sel.x + sel.w + margin, outward = 1;
  if (tx + t.w > S.cssW - edge) { tx = sel.x - t.w - margin; outward = -1; if (tx < edge) { tx = sel.x + sel.w - t.w - margin; outward = 0; } }
  const ty = clamp(sel.y + sel.h - t.h, edge, Math.max(edge, S.cssH - t.h - edge));
  place(tools, tx, ty);

  const popOut = (card, button) => {
    if (!button || !card.classList.contains('show')) return;
    const c = size(card);
    const br = button.getBoundingClientRect();
    let cx = outward >= 0 ? tx + t.w + margin : tx - margin - c.w;
    if (cx + c.w > S.cssW - edge) cx = tx - margin - c.w;
    if (cx < edge) cx = tx + t.w + margin;
    let cy = clamp(br.top + br.height / 2 - c.h / 2, edge, S.cssH - c.h - edge);
    if (hasActions && rectsOverlap({ x: cx - margin, y: cy - margin, w: c.w + margin * 2, h: c.h + margin * 2 }, { x: ax, y: ay, w: a.w, h: a.h })) {
      cy = Math.max(edge, ay - margin - c.h);
    }
    place(card, cx, cy);
  };
  popOut($('colors'), els.colorBtn);
  popOut($('zoom'), els.tool.magnifier);
  popOut($('aspect'), els.aspectBtn);
}
const rectsOverlap = (p, q) => p.x < q.x + q.w && p.x + p.w > q.x && p.y < q.y + q.h && p.y + p.h > q.y;

// ------------------------------------------------------------------ interaction

const pointOf = (e) => ({ x: clamp(e.clientX, 0, S.cssW), y: clamp(e.clientY, 0, S.cssH) });
const inSel = (p) => p.x >= S.sel.x && p.x <= S.sel.x + S.sel.w && p.y >= S.sel.y && p.y <= S.sel.y + S.sel.h;
function handleAt(p) { return HANDLES.find((h) => { const q = handlePoint(h, S.sel); return Math.hypot(q.x - p.x, q.y - p.y) <= 8; }) || null; }

function squared(a, b) { const side = Math.max(Math.abs(b.x - a.x), Math.abs(b.y - a.y)); return { x: a.x + (b.x >= a.x ? side : -side), y: a.y + (b.y >= a.y ? side : -side) }; }
function snapped(a, b) {
  const dx = b.x - a.x, dy = b.y - a.y, len = Math.hypot(dx, dy), step = Math.PI / 4;
  const angle = Math.round(Math.atan2(dy, dx) / step) * step;
  return { x: a.x + Math.cos(angle) * len, y: a.y + Math.sin(angle) * len };
}

// A rectangle anchored at `anchor`, stretched toward `p`, locked to ratio r (width / height) and kept on screen.
function lockedRect(anchor, p, r) {
  const dx = p.x >= anchor.x ? 1 : -1, dy = p.y >= anchor.y ? 1 : -1;
  const availW = dx > 0 ? S.cssW - anchor.x : anchor.x, availH = dy > 0 ? S.cssH - anchor.y : anchor.y;
  const w = Math.min(Math.max(Math.abs(p.x - anchor.x), Math.abs(p.y - anchor.y) * r), availW, availH * r);
  const h = w / r;
  return { x: dx > 0 ? anchor.x : anchor.x - w, y: dy > 0 ? anchor.y : anchor.y - h, w, h };
}
function lockedEdgeRect(h, o, p, r) {
  if (h === 'l' || h === 'r') {
    const ax = h === 'r' ? o.x : o.x + o.w, avail = h === 'r' ? S.cssW - ax : ax;
    const midY = o.y + o.h / 2, maxH = 2 * Math.min(midY, S.cssH - midY);
    const w = Math.min(Math.abs(p.x - ax), avail, maxH * r), ht = w / r;
    return { x: h === 'r' ? ax : ax - w, y: midY - ht / 2, w, h: ht };
  }
  const ay = h === 'b' ? o.y : o.y + o.h, avail = h === 'b' ? S.cssH - ay : ay;
  const midX = o.x + o.w / 2, maxW = 2 * Math.min(midX, S.cssW - midX);
  const ht = Math.min(Math.abs(p.y - ay), avail, maxW / r), w = ht * r;
  return { x: midX - w / 2, y: h === 'b' ? ay : ay - ht, w, h: ht };
}
function setLocked(center, width, r) {
  const w = Math.max(20, Math.min(width, S.cssW, S.cssH * r)), h = w / r;
  S.sel = { x: clamp(center.x - w / 2, 0, S.cssW - w), y: clamp(center.y - h / 2, 0, S.cssH - h), w, h };
  syncToolbars(); draw();
}

function setAspect(id) {
  S.aspect = id;
  cv.send('overlay:aspect', id);
  const r = aspectRatio();
  if (S.phase === 'editing' && r) {
    S.cutout = null;
    const width = Math.min(S.sel.w, S.sel.h * r);
    setLocked({ x: S.sel.x + S.sel.w / 2, y: S.sel.y + S.sel.h / 2 }, width, r);
  } else { syncToolbars(); draw(); }
}

canvas.addEventListener('mousedown', (e) => {
  if (e.button !== 0) return;
  const p = pointOf(e);
  commitText();
  S.paletteOpen = false; S.aspectOpen = false;
  if (S.phase === 'idle') return beginSelection(p);
  if (S.phase !== 'editing') return;
  const h = handleAt(p);
  if (h) { dropCutout(); S.drag = { type: 'resize', h, orig: { ...S.sel } }; syncToolbars(); return; }
  if (S.tool === 'move') {
    if (inSel(p)) { dropCutout(); S.drag = { type: 'move', from: p, orig: { ...S.sel } }; }
    else { dropCutout(); S.annotations = []; beginSelection(p); }
    syncToolbars();
    return;
  }
  if (!inSel(p)) { syncToolbars(); return; }
  if (S.tool === 'text') return startText(p);
  const a = { kind: S.tool, color: S.color, width: S.width, sx: p.x, sy: p.y, ex: p.x, ey: p.y, points: [p], text: '', zoom: S.zoom, pixelScale: S.scale };
  S.current = a; S.drag = { type: 'draw' };
  syncToolbars();
});

function beginSelection(p) {
  S.phase = 'selecting'; S.quiet = false;
  S.drag = { type: 'select', anchor: p };
  S.sel = { x: p.x, y: p.y, w: 0, h: 0 };
  hideToolbars();
  cv.send('overlay:began');
  draw();
}

window.addEventListener('mousemove', (e) => {
  if (!S.drag) return;
  const p = pointOf(e), r = aspectRatio(), d = S.drag;
  if (d.type === 'select') {
    S.sel = r ? lockedRect(d.anchor, p, r) : { x: Math.min(d.anchor.x, p.x), y: Math.min(d.anchor.y, p.y), w: Math.abs(p.x - d.anchor.x), h: Math.abs(p.y - d.anchor.y) };
  } else if (d.type === 'move') {
    const o = d.orig;
    S.sel = { ...o, x: clamp(o.x + p.x - d.from.x, 0, S.cssW - o.w), y: clamp(o.y + p.y - d.from.y, 0, S.cssH - o.h) };
    positionToolbars();
  } else if (d.type === 'resize') {
    const o = d.orig, h = d.h;
    if (r) {
      if ((movesLeft(h) || movesRight(h)) && (movesTop(h) || movesBottom(h))) {
        const anchor = { x: movesLeft(h) ? o.x + o.w : o.x, y: movesTop(h) ? o.y + o.h : o.y };
        S.sel = lockedRect(anchor, p, r);
      } else S.sel = lockedEdgeRect(h, o, p, r);
    } else {
      let minX = o.x, maxX = o.x + o.w, minY = o.y, maxY = o.y + o.h;
      if (movesLeft(h)) minX = p.x; if (movesRight(h)) maxX = p.x;
      if (movesTop(h)) minY = p.y; if (movesBottom(h)) maxY = p.y;
      S.sel = { x: Math.min(minX, maxX), y: Math.min(minY, maxY), w: Math.abs(maxX - minX), h: Math.abs(maxY - minY) };
    }
    positionToolbars();
  } else if (d.type === 'draw' && S.current) {
    const a = S.current, s = S.sel;
    const q = { x: clamp(p.x, s.x, s.x + s.w), y: clamp(p.y, s.y, s.y + s.h) };
    if (a.kind === 'pen' || a.kind === 'marker') a.points.push(q);
    else if (['rect', 'ellipse', 'magnifier', 'pixelate'].includes(a.kind)) { const t = e.shiftKey ? squared({ x: a.sx, y: a.sy }, q) : q; a.ex = t.x; a.ey = t.y; }
    else if (a.kind === 'line' || a.kind === 'arrow') { const t = e.shiftKey ? snapped({ x: a.sx, y: a.sy }, q) : q; a.ex = t.x; a.ey = t.y; }
  }
  draw();
});

window.addEventListener('mouseup', () => {
  const d = S.drag;
  if (!d) return;
  if (d.type === 'select') {
    if (S.sel.w < 5 || S.sel.h < 5) { S.phase = 'idle'; S.sel = { x: 0, y: 0, w: 0, h: 0 }; }
    else S.phase = 'editing';
  } else if (d.type === 'draw' && S.current) {
    const a = S.current;
    const ok = a.kind === 'pen' || a.kind === 'marker' ? a.points.length > 1
      : Math.hypot(a.ex - a.sx, a.ey - a.sy) > (a.kind === 'magnifier' || a.kind === 'pixelate' ? 8 : 2);
    if (ok) S.annotations.push(a);
    S.current = null;
  }
  S.drag = null;
  syncToolbars(); draw();
});

// Another overlay (on a second display) started a selection: this one goes quiet.
cv.on('overlay:began', () => {});

window.addEventListener('wheel', (e) => {
  if (S.phase !== 'editing') return;
  e.preventDefault();
  const r = aspectRatio();
  const delta = -e.deltaY;
  if (r && (S.tool === 'move' || e.altKey)) {
    S.cutout = null;
    setLocked({ x: S.sel.x + S.sel.w / 2, y: S.sel.y + S.sel.h / 2 }, S.sel.w * Math.exp(delta * 0.0015), r);
    return;
  }
  if (S.tool === 'move') return;
  S.wheelAcc = (S.wheelAcc || 0) + delta / 100;
  const steps = Math.trunc(S.wheelAcc);
  if (!steps) return;
  S.wheelAcc -= steps;
  adjustWidth(steps, { x: e.clientX, y: e.clientY });
}, { passive: false });

function adjustWidth(steps, at) {
  S.width = clamp(S.width + steps, 1, 16);
  if (S.current) S.current.width = S.width;
  S.widthHUD = at || { x: S.sel.x + S.sel.w / 2, y: S.sel.y + S.sel.h / 2 };
  clearTimeout(S.hudTimer);
  S.hudTimer = setTimeout(() => { S.widthHUD = null; draw(); }, 900);
  draw();
}

function setTool(t) { commitText(); S.tool = t; S.paletteOpen = false; S.aspectOpen = false; syncToolbars(); }
function stepZoom(d) { S.zoom = clamp(S.zoom + d, 1.5, 6); syncToolbars(); }

// ------------------------------------------------------------------ text tool

function startText(p) {
  const a = { kind: 'text', color: S.color, width: S.width, sx: p.x, sy: p.y, ex: p.x, ey: p.y, points: [], text: '', zoom: 1, pixelScale: S.scale };
  const input = $('textbox');
  input.value = '';
  input.style.display = 'block';
  input.style.left = (p.x - 2) + 'px'; input.style.top = p.y + 'px';
  input.style.font = Annotate.font(a);
  input.style.height = Math.ceil(Annotate.fontSize(a) * 1.35) + 'px';
  input.style.width = Math.max(120, S.sel.x + S.sel.w - p.x + 2) + 'px';
  input.style.color = S.color;
  S.text = { a, input };
  setTimeout(() => input.focus(), 0);
}
function commitText() {
  if (!S.text) return;
  const { a, input } = S.text;
  S.text = null;
  a.text = input.value;
  input.style.display = 'none'; input.blur();
  if (a.text.trim()) S.annotations.push(a);
  draw();
}
function cancelText() { if (!S.text) return; S.text.input.style.display = 'none'; S.text = null; draw(); }
$('textbox').addEventListener('keydown', (e) => {
  if (e.key === 'Enter') { e.preventDefault(); commitText(); }
  else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); cancelText(); }
});
$('textbox').addEventListener('mousedown', (e) => e.stopPropagation());
$('textbox').addEventListener('blur', () => commitText());

// ------------------------------------------------------------------ cut out, undo, finish

function dropCutout() { S.cutout = null; }

function cropCanvas(sel, withAnnotations) {
  const r = { x: Math.round(sel.x), y: Math.round(sel.y), w: Math.round(sel.w), h: Math.round(sel.h) };
  const pw = Math.max(1, Math.round(r.w * S.scale)), ph = Math.max(1, Math.round(r.h * S.scale));
  const c = document.createElement('canvas'); c.width = pw; c.height = ph;
  const x = c.getContext('2d');
  if (withAnnotations && S.cutout && sameRect(S.cutoutRect, r)) x.drawImage(S.cutout, 0, 0, pw, ph);
  else x.drawImage(S.img, Math.round(r.x * S.scale), Math.round(r.y * S.scale), pw, ph, 0, 0, pw, ph);
  if (withAnnotations) {
    x.save(); x.scale(pw / r.w, ph / r.h); x.translate(-r.x, -r.y);
    S.annotations.forEach((a) => Annotate.draw(x, a, S.img));
    x.restore();
  }
  return c;
}
const sameRect = (p, q) => p && q && p.x === q.x && p.y === q.y && p.w === q.w && p.h === q.h;

function toggleCutout() {
  commitText();
  if (S.cutout) { S.cutout = null; syncToolbars(); draw(); return; }
  if (S.phase !== 'editing' || S.busy) return;
  const r = { x: Math.round(S.sel.x), y: Math.round(S.sel.y), w: Math.round(S.sel.w), h: Math.round(S.sel.h) };
  S.busy = true; S.notice = 'Removing background…'; draw();
  setTimeout(() => {
    const result = Cutout.removeBackground(cropCanvas(S.sel, false));
    S.busy = false;
    if (result && sameRect(r, { x: Math.round(S.sel.x), y: Math.round(S.sel.y), w: Math.round(S.sel.w), h: Math.round(S.sel.h) })) { S.cutout = result; S.cutoutRect = r; S.notice = null; }
    else if (!result) { S.notice = 'No subject found'; setTimeout(() => { S.notice = null; draw(); }, 1600); }
    else S.notice = null;
    syncToolbars(); draw();
  }, 30);
}

function undo() {
  if (S.text) { cancelText(); return; }
  if (!S.annotations.length && S.cutout) { toggleCutout(); return; }
  S.annotations.pop(); draw();
}

function finish(action) {
  commitText();
  if (action === 'cancel' || S.phase !== 'editing') { cv.send('overlay:done', { action: 'cancel' }); return; }
  const strip = (c) => c.toDataURL('image/png').split(',')[1];
  cv.send('overlay:done', { action, annotated: strip(cropCanvas(S.sel, true)), clean: strip(cropCanvas(S.sel, false)) });
}

window.addEventListener('keydown', (e) => {
  if (e.target === $('textbox')) return;
  const ctrl = e.ctrlKey || e.metaKey;
  if (e.key === 'Escape') finish('cancel');
  else if (S.phase === 'editing' && ctrl && e.key.toLowerCase() === 'c') { e.preventDefault(); finish('copy'); }
  else if (S.phase === 'editing' && ctrl && e.key.toLowerCase() === 's') { e.preventDefault(); finish('save'); }
  else if (S.phase === 'editing' && ctrl && e.key.toLowerCase() === 'z') { e.preventDefault(); undo(); }
  else if (S.phase === 'editing' && e.key === ']') adjustWidth(1);
  else if (S.phase === 'editing' && e.key === '[') adjustWidth(-1);
});

window.addEventListener('contextmenu', (e) => e.preventDefault());

// Test hook used by the --e2e run: lets a script read the overlay state.
window.__cvState = () => ({ phase: S.phase, sel: S.sel, tool: S.tool, annotations: S.annotations.length, scale: S.scale, cutout: !!S.cutout });
