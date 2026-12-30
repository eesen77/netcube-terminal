'use strict';
// Host → page: d<base64> data, s<cols>,<rows> size, p<text> paste, f<px> font size, F<name> font, h<lines> history, t<name> theme, g focus, H0/H1 highlighting, x whole text
// Page → host: r<cols>,<rows> size, a ack, i<text> typed input, n<text> automatic reply, b<latin1> binary, c<text> copy, v paste request, l<url>, z±1 zoom, k break signal, x<text> whole text, S save request
const host = window.chrome.webview, post = m => host.postMessage(m);
const params = new URLSearchParams(location.search), isLog = params.has('log');
if (isLog) document.body.classList.add('log');
const ansi = list => Object.fromEntries(['black','red','green','yellow','blue','magenta','cyan','white','brightBlack','brightRed','brightGreen','brightYellow','brightBlue','brightMagenta','brightCyan','brightWhite'].map((n, i) => [n, '#' + list.split(' ')[i]]));
const palettes = {
  grafit: { background: '#1e1e1e', foreground: '#d4d4d4', cursor: '#d4d4d4', selectionBackground: '#5a82aa80', ...ansi('000000 cd3131 0dbc79 c5a332 4f8fd6 bc3fbc 11a8cd d4d4d4 767676 f14c4c 23d18b e5d25a 6cadf0 d670d6 29b8db ffffff') },
  siyah: { background: '#000000', foreground: '#cccccc', cursor: '#cccccc', selectionBackground: '#6a6a6a99', ...ansi('0c0c0c c50f1f 13a10e c19c00 3b78ff 881798 3a96dd cccccc 767676 e74856 16c60c f9f1a5 6c9cff b4009e 61d6d6 f2f2f2') },
  acik: { background: '#ffffff', foreground: '#1f1f1f', cursor: '#1f1f1f', selectionBackground: '#8fb5dc80', ...ansi('000000 cd3131 0a7a4a 8a6a00 0451a5 a0129c 0a7088 555555 666666 cd3131 107c41 8a6a00 0451a5 bc05bc 0a7088 8a8a8a') },
  lacivert: { background: '#0f141b', foreground: '#dbe4ee', cursor: '#dbe4ee', selectionBackground: '#2f6f8f99', ...ansi('1c2530 f0616d 5fd38d e8c25a 5aa9f0 c58af0 3fd0c4 c8d3de 637589 ff8790 86e8ab f6d983 86c3ff dcb0ff 74e6dc ffffff') }
};
const family = name => JSON.stringify((name || 'Cascadia Mono').replace(/["\\]/g, '')) + ', "Cascadia Mono", Consolas, "Courier New", monospace';
const term = new Terminal({
  fontFamily: family(params.get('family')), fontSize: +params.get('font') || 14,
  scrollback: isLog ? 200000 : +params.get('lines') || 20000, cursorBlink: !isLog, disableStdin: isLog, allowProposedApi: true,
  theme: palettes[params.get('theme')] || palettes.grafit
});
const fit = new FitAddon.FitAddon(), search = new SearchAddon.SearchAddon();
term.loadAddon(fit); term.loadAddon(search);
term.loadAddon(new WebLinksAddon.WebLinksAddon((e, url) => { if (e.ctrlKey) post('l' + url); }));
term.open(document.getElementById('term'));

// Replies the terminal sends by itself (status, focus, mouse, colour queries): MultiExec must not copy these to other hosts.
const auto = /^\x1b(\[[?>=]?[\d;]*\$?[cRny]|\[[IO]|\[<|\[M|[\]P])/;

const colours = highlight.attach(term, params.has('hl'));
function paint(name) {
  const p = palettes[name] || palettes.grafit;
  term.options.theme = p; document.body.style.background = p.background; colours.repaint();
}
paint(params.get('theme'));

function doFit() {
  if (isLog || !document.body.clientWidth || !document.body.clientHeight) return;
  fit.fit();
}
new ResizeObserver(doFit).observe(document.body);
term.onResize(s => { if (!isLog) post('r' + s.cols + ',' + s.rows); });
if (!isLog) { term.onData(d => post((auto.test(d) ? 'n' : 'i') + d)); term.onBinary(d => post('b' + d)); }

const box = document.getElementById('find'), q = document.getElementById('q');
const rx = document.getElementById('rx'), cs = document.getElementById('cs');
[q.placeholder, rx.title, cs.title] = (params.get('find') || '||').split('|');
function find(forward) {
  let ok = true;
  if (q.value) {
    const o = { regex: rx.classList.contains('on'), caseSensitive: cs.classList.contains('on') };
    try { if (o.regex) new RegExp(q.value); ok = forward ? search.findNext(q.value, o) : search.findPrevious(q.value, o); } catch { ok = false; }
  }
  q.classList.toggle('none', !ok);
}
const openFind = () => { box.hidden = false; q.focus(); q.select(); };
const closeFind = () => { box.hidden = true; search.clearDecorations(); term.focus(); };
q.onkeydown = e => {
  if (e.key === 'Escape') closeFind();
  else if (e.key === 'Enter') find(!e.shiftKey);
};
document.getElementById('prev').onclick = () => find(false);
document.getElementById('next').onclick = () => find(true);
for (const b of [rx, cs]) b.onclick = () => { b.classList.toggle('on'); q.focus(); find(true); };
document.getElementById('close').onclick = closeFind;

term.attachCustomKeyEventHandler(e => {
  if (!e.ctrlKey || !e.shiftKey || e.altKey) return true;
  const action = { KeyC: () => post('c' + term.getSelection()), KeyV: () => post('v'), KeyF: openFind, KeyB: () => post('k'), KeyS: () => post('S') }[e.code];
  if (!action) return true;
  e.preventDefault();
  if (e.type === 'keydown') action();
  return false;
});
const el = document.getElementById('term');
el.addEventListener('mouseup', e => { if (e.button === 0 && term.hasSelection()) post('c' + term.getSelection()); });
window.addEventListener('contextmenu', e => { e.preventDefault(); if (!isLog && !box.contains(e.target)) post('v'); });
window.addEventListener('wheel', e => { if (e.ctrlKey) { e.preventDefault(); post('z' + (e.deltaY < 0 ? 1 : -1)); } }, { passive: false, capture: true });
window.addEventListener('dragover', e => e.preventDefault());
window.addEventListener('drop', e => e.preventDefault());

/** Everything in the buffer; lines the terminal had to wrap are whole again. */
function allText() {
  const b = term.buffer.active, out = [];
  for (let y = 0; y < b.length; y++) {
    const line = b.getLine(y), more = y + 1 < b.length && b.getLine(y + 1).isWrapped, t = line.translateToString(!more);
    if (line.isWrapped && out.length) out[out.length - 1] += t; else out.push(t);
  }
  while (out.length && !out[out.length - 1].trim()) out.pop();
  return out.join('\r\n') + (out.length ? '\r\n' : '');
}

host.addEventListener('message', e => {
  const m = e.data, body = m.slice(1);
  switch (m[0]) {
    case 'd': term.write(Uint8Array.from(atob(body), c => c.charCodeAt(0)), () => post('a')); break;
    case 's': { const [c, r] = body.split(',').map(Number); if (c > 0 && r > 0 && c < 2000 && r < 1000) term.resize(c, r); post('a'); break; }
    case 'p': term.paste(body); break;
    case 'f': term.options.fontSize = +body; doFit(); break;
    case 'F': term.options.fontFamily = family(body); doFit(); break;
    case 'h': if (!isLog) term.options.scrollback = +body; break;
    case 't': paint(body); break;
    case 'g': term.focus(); break;
    case 'x': post('x' + allText()); break;
    case 'H': colours.enable(body === '1'); break;
  }
});
doFit();
post('r' + term.cols + ',' + term.rows);
term.focus();
