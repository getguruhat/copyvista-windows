'use strict';
// Blacks out sensitive text in a screenshot before it is saved or indexed, so published docs don't leak emails,
// keys or card numbers. It reads the image with Windows OCR (on-device), finds matches, paints solid boxes over them
// (not a blur, which can be undone), then reads the result again to confirm the matches are gone.

const KINDS = ['email', 'secrets', 'cards', 'phone'];
const DEFAULT_KINDS = ['email', 'secrets', 'cards'];

function kindsFrom(value) {
  if (typeof value === 'string') return kindsFrom([value]);
  if (typeof value === 'boolean') return value ? [...DEFAULT_KINDS] : [];
  if (!Array.isArray(value)) return [];
  const out = new Set();
  for (const item of value) {
    if (typeof item !== 'string') continue;
    const t = item.toLowerCase().trim();
    if (t === 'all') return [...KINDS];
    if (t === 'true' || t === 'default') DEFAULT_KINDS.forEach((k) => out.add(k));
    else if (['secret', 'key', 'keys', 'token', 'tokens'].includes(t)) out.add('secrets');
    else if (t === 'card') out.add('cards');
    else if (KINDS.includes(t)) out.add(t);
  }
  return [...out];
}

const emailRE = /[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}/gi;
const cardRE = /(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)/g;
const phoneRE = /(?<!\d)\+?\d[\d ().\-]{8,}\d(?!\d)/g;
const genericTokenRE = /[A-Za-z0-9_\-]{32,}/g;
const secretREs = [
  /sk-[A-Za-z0-9_\-]{16,}/g,
  /gh[pousr]_[A-Za-z0-9]{20,}/g,
  /github_pat_[A-Za-z0-9_]{20,}/g,
  /AKIA[0-9A-Z]{16}/g,
  /xox[abprs]-[A-Za-z0-9\-]{10,}/g,
  /AIza[0-9A-Za-z_\-]{30,}/g,
  /eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{4,}/g,
  /bearer\s+[A-Za-z0-9._~+/=\-]{16,}/gi,
  /(?:api[_-]?key|secret|token|password|passwd)\s*[:=]\s*\S{6,}/gi,
  /-----BEGIN [A-Z ]*PRIVATE KEY-----/g,
];

function luhn(digits) {
  let sum = 0;
  [...digits].reverse().forEach((ch, i) => {
    let d = Number(ch);
    if (i % 2 === 1) { d *= 2; if (d > 9) d -= 9; }
    sum += d;
  });
  return sum % 10 === 0;
}

const escapeRE = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** Every sensitive range in one line of text, longest first, never overlapping. */
function matches(text, kinds, literals = []) {
  const found = [];
  const collect = (re, kind, accept = () => true) => {
    for (const m of text.matchAll(new RegExp(re.source, re.flags.includes('g') ? re.flags : re.flags + 'g'))) {
      if (accept(m[0])) found.push({ start: m.index, end: m.index + m[0].length, kind });
    }
  };
  if (kinds.includes('email')) collect(emailRE, 'email');
  if (kinds.includes('secrets')) {
    secretREs.forEach((re) => collect(re, 'secrets'));
    collect(genericTokenRE, 'secrets', (t) => /\p{L}/u.test(t) && /\d/.test(t));
  }
  if (kinds.includes('cards')) {
    collect(cardRE, 'cards', (s) => {
      const d = s.replace(/\D/g, '');
      return d.length >= 13 && d.length <= 19 && luhn(d);
    });
  }
  if (kinds.includes('phone')) collect(phoneRE, 'phone', (s) => { const n = s.replace(/\D/g, '').length; return n >= 10 && n <= 15; });
  for (const lit of literals) collect(new RegExp(escapeRE(lit), 'gi'), 'text');

  found.sort((a, b) => (a.start !== b.start ? a.start - b.start : (b.end - b.start) - (a.end - a.start)));
  const kept = [];
  for (const f of found) {
    const last = kept[kept.length - 1];
    if (last && f.start < last.end) continue;
    kept.push(f);
  }
  return kept;
}

/** Boxes (pixels) for each match, from the OCR words the match overlaps. */
function boxesFor(reading, kinds, literals) {
  const boxes = [];
  for (const line of reading.lines) {
    // Rebuild the line from its words so character offsets map back to word boxes.
    let text = '';
    const spans = [];
    for (const w of line.words) {
      if (text) text += ' ';
      spans.push({ start: text.length, end: text.length + w.t.length, w });
      text += w.t;
    }
    for (const m of matches(text, kinds, literals)) {
      const hit = spans.filter((s) => s.start < m.end && s.end > m.start).map((s) => s.w);
      if (!hit.length) continue;
      const x1 = Math.min(...hit.map((w) => w.x)), y1 = Math.min(...hit.map((w) => w.y));
      const x2 = Math.max(...hit.map((w) => w.x + w.w)), y2 = Math.max(...hit.map((w) => w.y + w.h));
      boxes.push({ x: x1, y: y1, w: x2 - x1, h: y2 - y1, kind: m.kind });
    }
  }
  return boxes;
}

/**
 * `paint(png, boxes)` returns new PNG bytes with the boxes filled; `recognize(png)` returns an OCR reading.
 * Resolves to { png, counts, remaining, total }.
 */
async function redact(png, { kinds, literals = [] }, { recognize, paint }) {
  const extra = literals.map((s) => String(s).trim()).filter((s) => s.length >= 3);
  if (!kinds.length && !extra.length) return { png, counts: {}, remaining: 0, total: 0 };
  const reading = await recognize(png);
  const boxes = boxesFor(reading, kinds, extra);
  if (!boxes.length) return { png, counts: {}, remaining: 0, total: 0 };
  const painted = await paint(png, boxes);
  const counts = {};
  boxes.forEach((b) => { counts[b.kind] = (counts[b.kind] || 0) + 1; });
  const again = await recognize(painted);
  return { png: painted, counts, remaining: boxesFor(again, kinds, extra).length, total: boxes.length };
}

module.exports = { redact, kindsFrom, matches, luhn, boxesFor, DEFAULT_KINDS, KINDS };
