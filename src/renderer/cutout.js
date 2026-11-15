// "Cut out": removes the background around the main subject of a selection.
// macOS uses Apple's Vision "lift subject" model. Windows has no equivalent built in, so this flood-fills from the
// edges through pixels that look like the background (the dominant edge colours), which works well for screenshots
// of objects, logos and UI on plain or gradient-free backgrounds. It returns null when nothing sensible is found.
(function () {
  function removeBackground(source) {
    const w = source.width, h = source.height;
    const g = source.getContext('2d', { willReadFrequently: true });
    const data = g.getImageData(0, 0, w, h);
    const px = data.data;

    // 1. Dominant colours around the edge (5 bits per channel).
    const hist = new Map();
    const key = (i) => ((px[i] >> 3) << 10) | ((px[i + 1] >> 3) << 5) | (px[i + 2] >> 3);
    let edge = 0;
    const sample = (x, y) => { const i = (y * w + x) * 4; const k = key(i); const e = hist.get(k) || { n: 0, r: 0, g: 0, b: 0 }; e.n++; e.r += px[i]; e.g += px[i + 1]; e.b += px[i + 2]; hist.set(k, e); edge++; };
    for (let x = 0; x < w; x++) { sample(x, 0); sample(x, h - 1); }
    for (let y = 1; y < h - 1; y++) { sample(0, y); sample(w - 1, y); }
    const bg = [...hist.values()].filter((e) => e.n / edge >= 0.08).sort((a, b) => b.n - a.n).slice(0, 4)
      .map((e) => [e.r / e.n, e.g / e.n, e.b / e.n]);
    if (!bg.length) return null;

    const TOL = 30 * 30;
    const isBg = (i) => {
      for (const c of bg) {
        const dr = px[i] - c[0], dg = px[i + 1] - c[1], db = px[i + 2] - c[2];
        if (dr * dr + dg * dg + db * db <= TOL) return true;
      }
      return false;
    };

    // 2. Flood fill from every edge pixel through background-looking pixels.
    const seen = new Uint8Array(w * h);
    const stack = new Int32Array(w * h);
    let sp = 0, removed = 0;
    const push = (x, y) => {
      const p = y * w + x;
      if (seen[p]) return;
      if (!isBg(p * 4)) return;
      seen[p] = 1; stack[sp++] = p;
    };
    for (let x = 0; x < w; x++) { push(x, 0); push(x, h - 1); }
    for (let y = 0; y < h; y++) { push(0, y); push(w - 1, y); }
    while (sp) {
      const p = stack[--sp];
      removed++;
      const x = p % w, y = (p / w) | 0;
      if (x > 0) push(x - 1, y);
      if (x < w - 1) push(x + 1, y);
      if (y > 0) push(x, y - 1);
      if (y < h - 1) push(x, y + 1);
    }
    const share = removed / (w * h);
    if (share < 0.03 || share > 0.97) return null;

    // 3. Clear the background, soften the boundary by one pixel.
    for (let p = 0; p < w * h; p++) {
      if (seen[p]) { px[p * 4 + 3] = 0; continue; }
      const x = p % w, y = (p / w) | 0;
      const near = (x > 0 && seen[p - 1]) || (x < w - 1 && seen[p + 1]) || (y > 0 && seen[p - w]) || (y < h - 1 && seen[p + w]);
      if (near) px[p * 4 + 3] = 170;
    }
    const out = document.createElement('canvas');
    out.width = w; out.height = h;
    out.getContext('2d').putImageData(data, 0, 0);
    return out;
  }
  window.Cutout = { removeBackground };
})();
