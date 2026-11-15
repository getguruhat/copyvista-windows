'use strict';
// Checks GitHub for a newer release. Quiet when there's nothing new, no network, or the repo has no releases.
const https = require('https');

const REPO = 'getguruhat/copyvista-windows';

function newer(a, b) {
  const pa = String(a).replace(/^v/, '').split('.').map(Number), pb = String(b).replace(/^v/, '').split('.').map(Number);
  for (let i = 0; i < 3; i++) { if ((pa[i] || 0) !== (pb[i] || 0)) return (pa[i] || 0) > (pb[i] || 0); }
  return false;
}

function check(current) {
  return new Promise((resolve) => {
    const req = https.get({ host: 'api.github.com', path: `/repos/${REPO}/releases/latest`, headers: { 'User-Agent': 'CopyVista', Accept: 'application/vnd.github+json' }, timeout: 8000 }, (res) => {
      let body = '';
      res.on('data', (c) => { body += c; });
      res.on('end', () => {
        try {
          const r = JSON.parse(body);
          if (res.statusCode === 200 && r.tag_name && newer(r.tag_name, current)) resolve({ version: r.tag_name.replace(/^v/, ''), page: r.html_url });
          else resolve(null);
        } catch { resolve(null); }
      });
    });
    req.on('error', () => resolve(null));
    req.on('timeout', () => { req.destroy(); resolve(null); });
  });
}

module.exports = { check, newer };
