// Builds assets/CopyVista.ico from the 1024px PNG by embedding resized PNGs (ICO supports PNG payloads).
// Uses Electron's nativeImage so no extra dependency is needed:  npx electron scripts/make-ico.js
const { app, nativeImage } = require('electron');
const fs = require('fs');
const path = require('path');

app.whenReady().then(() => {
  const src = nativeImage.createFromPath(path.join(__dirname, '..', 'assets', 'CopyVistaIcon.png'));
  const sizes = [16, 24, 32, 48, 64, 128, 256];
  const images = sizes.map((s) => src.resize({ width: s, height: s, quality: 'best' }).toPNG());
  const header = Buffer.alloc(6);
  header.writeUInt16LE(1, 2); header.writeUInt16LE(sizes.length, 4);
  let offset = 6 + sizes.length * 16;
  const entries = sizes.map((s, i) => {
    const e = Buffer.alloc(16);
    e[0] = s === 256 ? 0 : s; e[1] = s === 256 ? 0 : s; e.writeUInt16LE(1, 4); e.writeUInt16LE(32, 6);
    e.writeUInt32LE(images[i].length, 8); e.writeUInt32LE(offset, 12);
    offset += images[i].length;
    return e;
  });
  fs.writeFileSync(path.join(__dirname, '..', 'assets', 'CopyVista.ico'), Buffer.concat([header, ...entries, ...images]));
  console.log('wrote assets/CopyVista.ico');
  app.quit();
});
