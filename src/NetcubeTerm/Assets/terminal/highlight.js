'use strict';
// Colours words and addresses in plain output. Text the server coloured itself and full screen programs are left alone.
const highlight = (() => {
  const w = s => new RegExp('(?<![\\w.-])(?:' + s + ')(?![\\w?-])', 'gi');
  // Counters such as "0 input errors" are good news.
  const rules = [
    ['cyan', /(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?:\/\d{1,2})?(?![\w.]*\w)|(?<![\w.:-])(?:[0-9a-f]{4}\.[0-9a-f]{4}\.[0-9a-f]{4}|(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2})(?![\w:-])/gi],
    ['red', w('(?<!\\b(?:0|no) (?:[\\w-]+ ){0,2})(?:administratively down|err-?disabled|not ?connect(?:ed)?|down|errors?|fail(?:ed|ures?)?|denied|refused|rejected|invalid|critical|fatal|unreachable|timed out|timeout|hata)')],
    ['yellow', w('warnings?|warn|disabled|blocking|degraded|inactive|uyarı')],
    ['green', w('up|connected|ok|established|success(?:ful(?:ly)?)?|succeeded|enabled|online|active')]
  ];
  /** @returns [start, length, colour] of each match; the first rule wins where two overlap. */
  function match(text) {
    const r = [];
    for (const [colour, rx] of rules) for (const m of text.matchAll(rx))
      if (!r.some(x => m.index < x[0] + x[1] && x[0] < m.index + m[0].length)) r.push([m.index, m[0].length, colour]);
    return r.sort((a, b) => a[0] - b[0]);
  }

  function attach(term, on) {
    let timer = 0, entries = [];
    const drop = e => { e.parts.forEach(d => d.dispose()); e.marker.dispose(); };
    const clear = () => { entries.forEach(drop); entries = []; };
    function scan() {
      timer = 0;
      const buf = term.buffer.active;
      if (!on || buf.type !== 'normal') return;
      const known = new Map();
      entries = entries.filter(e => e.marker.line >= 0 || (drop(e), false));
      for (const e of entries) known.set(e.marker.line, e);
      const cursor = buf.baseY + buf.cursorY, theme = term.options.theme; let cell;
      for (let y = buf.viewportY; y < Math.min(buf.length, buf.viewportY + term.rows); y++) {
        const line = buf.getLine(y); if (!line) continue;
        let text = ''; const cols = [], plain = [];
        for (let x = 0; x < line.length; x++) {
          cell = line.getCell(x, cell); if (!cell.getWidth()) continue;
          const c = cell.getChars() || ' ';
          for (let i = 0; i < c.length; i++) { cols.push(x); plain.push(cell.isFgDefault() && !cell.isInverse()); }
          text += c;
        }
        const found = match(text.trimEnd()).filter(([s, n]) => plain.slice(s, s + n).every(Boolean));
        const sig = found.map(([s, n, c]) => `${cols[s]},${n},${c}`).join(';'), old = known.get(y);
        if ((old ? old.sig : '') === sig) continue;
        if (old) { drop(old); entries.splice(entries.indexOf(old), 1); }
        if (!sig) continue;
        const marker = term.registerMarker(y - cursor); if (!marker) continue;
        entries.push({ marker, sig, parts: found.map(([s, n, c]) => term.registerDecoration({ marker, x: cols[s], width: cols[s + n - 1] - cols[s] + 1, foregroundColor: theme[c] })).filter(Boolean) });
      }
      while (entries.length > 1000) drop(entries.shift());
    }
    const later = () => { if (on && !timer) timer = setTimeout(scan, 80); };
    term.onWriteParsed(later); term.onScroll(later); term.onResize(later); term.onRender(later);
    return { enable(v) { on = v; clear(); later(); }, repaint() { clear(); later(); } };
  }
  return { match, attach };
})();
if (typeof module !== 'undefined') module.exports = highlight;
