// Builds CopyVista for Windows (arm64 and x64) from any OS:  npm run pack [-- arm64|x64]
const { packager } = require('@electron/packager');
const path = require('path');
const fs = require('fs');

(async () => {
  const root = path.join(__dirname, '..');
  const archs = process.argv.slice(2).filter((a) => ['arm64', 'x64'].includes(a));
  const pkg = require(path.join(root, 'package.json'));
  const paths = await packager({
    dir: root,
    out: path.join(root, 'dist'),
    name: 'CopyVista',
    platform: 'win32',
    arch: archs.length ? archs : ['arm64', 'x64'],
    overwrite: true,
    asar: false, // the PowerShell helpers must stay real files
    prune: true,
    icon: path.join(root, 'assets', 'CopyVista.ico'),
    appVersion: pkg.version,
    win32metadata: { CompanyName: 'GuruHat', ProductName: 'CopyVista', FileDescription: 'CopyVista' },
    afterComplete: [async (opts) => { fs.copyFileSync(path.join(root, 'copyvista-mcp.cmd'), path.join(opts.buildPath, 'copyvista-mcp.cmd')); }],
    ignore: [/^\/dist/, /^\/out/, /^\/docs/, /^\/scripts/, /^\/\.git/, /\.zip$/, /^\/README/],
  });
  fs.writeFileSync(path.join(root, 'dist', 'paths.json'), JSON.stringify(paths, null, 2));
  console.log(paths.join('\n'));
})().catch((e) => { console.error(e); process.exit(1); });
