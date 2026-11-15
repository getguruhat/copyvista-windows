'use strict';
// Works out what a screenshot shows from its on-screen text and the app it was taken in.
// Windows has no on-device language model to call, so naming is heuristic: the most telling line of text
// becomes the file name and keywords plus the app pick the category folder.

const CATEGORIES = ['Code', 'Design', 'Web', 'Chat', 'Documents', 'Photos', 'Video', 'Games', 'Finance', 'Errors', 'Other'];

const APP_CATEGORY = [
  [/code|studio|devenv|idea|pycharm|webstorm|rider|clion|sublime|notepad\+\+|terminal|powershell|cmd|bash|wsl|git|xcode|vim|emacs|cursor|windsurf/i, 'Code'],
  [/figma|photoshop|illustrator|sketch|canva|gimp|inkscape|blender|affinity|xd|lightroom/i, 'Design'],
  [/chrome|edge|firefox|brave|opera|vivaldi|safari|arc/i, 'Web'],
  [/slack|teams|discord|telegram|whatsapp|signal|messenger|outlook|mail|thunderbird|zoom|skype/i, 'Chat'],
  [/word|excel|powerpoint|onenote|acrobat|reader|pdf|notion|obsidian|evernote|libreoffice|writer|calc|sheets|docs|notepad$/i, 'Documents'],
  [/photos|paint|snip/i, 'Photos'],
  [/vlc|media|netflix|youtube|spotify|obs|premiere|resolve|davinci|capcut|clipchamp/i, 'Video'],
  [/steam|epic|game|xbox|minecraft|riot|battle\.net|origin/i, 'Games'],
  [/quicken|ynab|bank|invoice|quickbooks|wallet|coinbase|binance|paypal|stripe/i, 'Finance'],
];

const TEXT_CATEGORY = [
  [/\b(error|exception|failed|failure|fatal|traceback|stack trace|cannot|can't|unable to|not found|0x[0-9a-f]{4,}|segmentation fault|undefined)\b/i, 'Errors'],
  [/\b(invoice|total due|amount due|receipt|balance|payment|subtotal|tax|\$\s?\d)/i, 'Finance'],
  [/\b(function|const |import |class |def |return |npm |git |commit|compiler|console\.log|exit code)\b/i, 'Code'],
];

function categoryFor(text, appName) {
  const t = text || '';
  const hit = TEXT_CATEGORY.find(([re]) => re.test(t));
  // Errors win over the app: an error dialog in a browser is still an error.
  if (hit && hit[1] === 'Errors') return 'Errors';
  const app = APP_CATEGORY.find(([re]) => re.test(appName || ''));
  if (app) return app[1];
  if (hit) return hit[1];
  return 'Other';
}

/** The most name-worthy line: mostly letters, a decent length, not boilerplate. */
function bestLine(text) {
  const lines = text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  const ok = lines.filter((line) => {
    const letters = [...line].filter((c) => /\p{L}/u.test(c)).length;
    return letters >= 6 && letters * 2 >= line.length;
  });
  if (!ok.length) return null;
  return ok.reduce((a, b) => (b.length > a.length ? b : a));
}

function analyze({ text = '', appName = null } = {}) {
  const line = bestLine(text);
  let base = line ? line.split(/\s+/).slice(0, 6).join(' ') : 'Screenshot';
  if (appName && !base.toLowerCase().includes(appName.toLowerCase())) base = `${appName} - ${base}`;
  return { name: base, category: categoryFor(text, appName), usedAI: false };
}

module.exports = { analyze, categoryFor, CATEGORIES };
