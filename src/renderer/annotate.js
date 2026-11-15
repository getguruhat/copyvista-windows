// Annotation drawing, shared by the live overlay and the final render. Ported from Annotation.swift.
// Coordinates are overlay CSS pixels; `src` (the screen snapshot) is sampled at `pixelScale` pixels per CSS pixel.
(function () {
  const TOOLS = ['move', 'rect', 'ellipse', 'arrow', 'line', 'pen', 'marker', 'magnifier', 'pixelate', 'text'];

  const rectOf = (a) => ({ x: Math.min(a.sx, a.ex), y: Math.min(a.sy, a.ey), w: Math.abs(a.ex - a.sx), h: Math.abs(a.ey - a.sy) });
  const fontSize = (a) => 10 + a.width * 4;
  const font = (a) => `600 ${fontSize(a)}px "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif`;

  function crop(a, img, area) {
    const s = a.pixelScale;
    const x = Math.max(0, Math.round(area.x * s)), y = Math.max(0, Math.round(area.y * s));
    const w = Math.min(img.naturalWidth - x, Math.round(area.w * s)), h = Math.min(img.naturalHeight - y, Math.round(area.h * s));
    return w > 0 && h > 0 ? { x, y, w, h } : null;
  }

  function drawArrow(ctx, a) {
    const dx = a.ex - a.sx, dy = a.ey - a.sy;
    const len = Math.hypot(dx, dy);
    if (len <= 1) return;
    const angle = Math.atan2(dy, dx);
    const head = Math.max(12, a.width * 4.5), spread = Math.PI / 6;
    const base = { x: a.ex - Math.cos(angle) * head * 0.8, y: a.ey - Math.sin(angle) * head * 0.8 };
    ctx.beginPath(); ctx.moveTo(a.sx, a.sy); ctx.lineTo(base.x, base.y);
    ctx.lineWidth = a.width; ctx.lineCap = 'round'; ctx.stroke();
    ctx.beginPath(); ctx.moveTo(a.ex, a.ey);
    ctx.lineTo(a.ex - Math.cos(angle - spread) * head, a.ey - Math.sin(angle - spread) * head);
    ctx.lineTo(a.ex - Math.cos(angle + spread) * head, a.ey - Math.sin(angle + spread) * head);
    ctx.closePath(); ctx.fill();
  }

  function polyline(ctx, a, width, alpha, cap) {
    if (a.points.length < 2) return;
    ctx.save();
    ctx.globalAlpha = alpha; ctx.lineWidth = width; ctx.lineCap = cap; ctx.lineJoin = 'round';
    ctx.beginPath(); ctx.moveTo(a.points[0].x, a.points[0].y);
    for (const p of a.points.slice(1)) ctx.lineTo(p.x, p.y);
    ctx.stroke();
    ctx.restore();
  }

  // The dragged rectangle is the area to magnify; the zoomed copy is drawn over it, centred, in a rounded frame.
  function drawMagnifier(ctx, a, img) {
    const area = rectOf(a);
    if (area.w <= 2 || area.h <= 2) return;
    const inset = { x: area.x + area.w / 2 - (area.w * a.zoom) / 2, y: area.y + area.h / 2 - (area.h * a.zoom) / 2, w: area.w * a.zoom, h: area.h * a.zoom };
    const c = crop(a, img, area);
    if (!c) return;
    const r = Math.min(14, Math.min(inset.w, inset.h) / 5);
    ctx.save();
    ctx.shadowColor = 'rgba(0,0,0,0.4)'; ctx.shadowBlur = 14; ctx.shadowOffsetY = 3;
    ctx.fillStyle = '#fff';
    ctx.beginPath(); ctx.roundRect(inset.x, inset.y, inset.w, inset.h, r); ctx.fill();
    ctx.restore();
    ctx.save();
    ctx.beginPath(); ctx.roundRect(inset.x, inset.y, inset.w, inset.h, r); ctx.clip();
    ctx.imageSmoothingQuality = 'high';
    ctx.drawImage(img, c.x, c.y, c.w, c.h, inset.x, inset.y, inset.w, inset.h);
    ctx.restore();
    ctx.save();
    ctx.strokeStyle = a.color; ctx.lineWidth = Math.max(2, a.width);
    ctx.beginPath(); ctx.roundRect(inset.x, inset.y, inset.w, inset.h, r); ctx.stroke();
    ctx.restore();
  }

  // Redaction: the dragged area is replaced with large blocks of its average colour. The original pixels are not kept
  // in the output, so the content can't be recovered from the saved image.
  function drawPixelate(ctx, a, img) {
    const area = rectOf(a);
    if (area.w <= 1 || area.h <= 1) return;
    const c = crop(a, img, area);
    if (!c) return;
    const block = Math.max(8, 6 + a.width * 2) * a.pixelScale;
    const cols = Math.max(1, Math.ceil(c.w / block)), rows = Math.max(1, Math.ceil(c.h / block));
    const small = document.createElement('canvas');
    small.width = cols; small.height = rows;
    const sg = small.getContext('2d');
    sg.imageSmoothingQuality = 'high';
    sg.drawImage(img, c.x, c.y, c.w, c.h, 0, 0, cols, rows);
    ctx.save();
    ctx.imageSmoothingEnabled = false;
    ctx.drawImage(small, 0, 0, cols, rows, area.x, area.y, area.w, area.h);
    ctx.restore();
  }

  function draw(ctx, a, img) {
    ctx.save();
    ctx.strokeStyle = a.color; ctx.fillStyle = a.color;
    switch (a.kind) {
      case 'rect': {
        const r = rectOf(a); ctx.lineWidth = a.width; ctx.lineJoin = 'miter'; ctx.strokeRect(r.x, r.y, r.w, r.h); break;
      }
      case 'ellipse': {
        const r = rectOf(a); ctx.lineWidth = a.width;
        ctx.beginPath(); ctx.ellipse(r.x + r.w / 2, r.y + r.h / 2, r.w / 2, r.h / 2, 0, 0, Math.PI * 2); ctx.stroke(); break;
      }
      case 'line':
        ctx.lineWidth = a.width; ctx.lineCap = 'round'; ctx.beginPath(); ctx.moveTo(a.sx, a.sy); ctx.lineTo(a.ex, a.ey); ctx.stroke(); break;
      case 'arrow': drawArrow(ctx, a); break;
      case 'pen': polyline(ctx, a, a.width, 1, 'round'); break;
      case 'marker': polyline(ctx, a, a.width * 4, 0.4, 'butt'); break;
      case 'magnifier': drawMagnifier(ctx, a, img); break;
      case 'pixelate': drawPixelate(ctx, a, img); break;
      case 'text':
        ctx.font = font(a); ctx.textBaseline = 'top';
        a.text.split('\n').forEach((line, i) => ctx.fillText(line, a.sx, a.sy + i * fontSize(a) * 1.25));
        break;
    }
    ctx.restore();
  }

  window.Annotate = { TOOLS, rectOf, fontSize, font, draw };
})();
