// Small stroke icons standing in for the macOS SF Symbols. icon('name') returns an <svg> string that inherits colour and size.
(function () {
  const P = {
    viewfinder: '<path d="M4 8V6a2 2 0 0 1 2-2h2M16 4h2a2 2 0 0 1 2 2v2M20 16v2a2 2 0 0 1-2 2h-2M8 20H6a2 2 0 0 1-2-2v-2"/>',
    camera: '<path d="M4 8V6a2 2 0 0 1 2-2h2M16 4h2a2 2 0 0 1 2 2v2M20 16v2a2 2 0 0 1-2 2h-2M8 20H6a2 2 0 0 1-2-2v-2"/><path d="M8.5 9.5h1.2l.8-1.2h3l.8 1.2h1.2a1 1 0 0 1 1 1V15a1 1 0 0 1-1 1h-7a1 1 0 0 1-1-1v-4.5a1 1 0 0 1 1-1z"/><circle cx="12" cy="12.6" r="1.6"/>',
    gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 13.5a7.7 7.7 0 0 0 0-3l1.9-1.5-2-3.4-2.3.9a7.5 7.5 0 0 0-2.6-1.5L14 2.5h-4l-.4 2.5a7.5 7.5 0 0 0-2.6 1.5l-2.3-.9-2 3.4 1.9 1.5a7.7 7.7 0 0 0 0 3l-1.9 1.5 2 3.4 2.3-.9a7.5 7.5 0 0 0 2.6 1.5l.4 2.5h4l.4-2.5a7.5 7.5 0 0 0 2.6-1.5l2.3.9 2-3.4z"/>',
    power: '<path d="M12 3v8"/><path d="M6.3 6.8a8 8 0 1 0 11.4 0"/>',
    photo: '<rect x="3" y="5" width="18" height="14" rx="2.5"/><circle cx="9" cy="10" r="1.6"/><path d="m4 17 5-4.5 4 3.5 3-2.5 4 3.5"/>',
    arrowUpRight: '<path d="M7 17 17 7M8 7h9v9"/>',
    chevronRight: '<path d="m9 6 6 6-6 6"/>',
    download: '<circle cx="12" cy="12" r="9"/><path d="M12 7.5v8M8.5 12.5 12 16l3.5-3.5"/>',
    pointer: '<path class="fill" d="M6 3.5v15.2l4-3.6 2.7 5.6 2.4-1.2-2.7-5.5 5.4-.4z"/>',
    rect: '<rect x="4" y="6" width="16" height="12" rx="1"/>',
    ellipse: '<ellipse cx="12" cy="12" rx="8.5" ry="6.5"/>',
    arrow: '<path d="M6 18 17 7M9 7h8v8"/>',
    line: '<path d="M6 18 18 6"/>',
    pen: '<path d="m15 5 4 4L9 19H5v-4z"/><path d="m13 7 4 4"/>',
    marker: '<path d="m14 4 6 6-7 7-6-6z"/><path d="m7 11-3 8 8-3"/><path d="M4 20h6"/>',
    magnifier: '<circle cx="10.5" cy="10.5" r="6"/><path d="m15 15 5 5M8 10.5h5M10.5 8v5"/>',
    pixelate: '<rect x="4" y="4" width="16" height="16" rx="2"/><path class="fill" d="M4 4h5.3v5.3H4zM14.7 4H20v5.3h-5.3zM9.3 9.3h5.4v5.4H9.3zM4 14.7h5.3V20H4zM14.7 14.7H20V20h-5.3z"/>',
    text: '<path d="M5 7V5h14v2M12 5v14M9 19h6"/>',
    palette: '<path d="M12 3a9 9 0 1 0 0 18c1.3 0 2-.8 2-1.7 0-1.3-1.2-1.6-1.2-2.8 0-.9.7-1.5 1.7-1.5H17a4 4 0 0 0 4-4C21 6.7 17 3 12 3z"/><circle cx="7.5" cy="11" r="1" class="fill"/><circle cx="10" cy="7.2" r="1" class="fill"/><circle cx="14.5" cy="7.2" r="1" class="fill"/>',
    aspect: '<rect x="3" y="6" width="18" height="12" rx="2"/><path d="M7 10v4M7 10h3M17 14v-4M17 14h-3"/>',
    undo: '<path d="M9 8 5 12l4 4"/><path d="M5 12h9a5 5 0 0 1 0 10h-2" transform="translate(0 -3)"/>',
    wand: '<path d="m5 19 9-9"/><path d="m12.5 7.5 4 4"/><path d="M17 3v3M15.5 4.5h3M20 9v2M19 10h2M6 5v2M5 6h2"/>',
    copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 8V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v8a2 2 0 0 0 2 2h2"/>',
    save: '<path d="M12 4v11M7.5 10.5 12 15l4.5-4.5"/><path d="M5 19h14"/>',
    close: '<path d="m6 6 12 12M18 6 6 18"/>',
    plus: '<path d="M12 6v12M6 12h12"/>',
    minus: '<path d="M6 12h12"/>',
    check: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
    warning: '<path d="M12 4 2.8 19.5h18.4z"/><path d="M12 10v4.5M12 17.2v.1"/>',
    heart: '<path class="fill" d="M12 20.5C5 15.6 3 12.6 3 9.5A4.5 4.5 0 0 1 7.5 5c1.8 0 3.3 1 4.5 2.7C13.2 6 14.7 5 16.5 5A4.5 4.5 0 0 1 21 9.5c0 3.1-2 6.1-9 11z"/>',
    sparkles: '<path class="fill" d="M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8z"/><path class="fill" d="M19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8z"/>',
    checkCircle: '<circle cx="12" cy="12" r="9"/><path d="m8 12.5 3 3 5-6"/>',
  };
  window.icon = (name, size) => `<svg class="i" viewBox="0 0 24 24" ${size ? `style="font-size:${size}px"` : ''}>${P[name] || ''}</svg>`;
  window.ICON_NAMES = Object.keys(P);
})();
