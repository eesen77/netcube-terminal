// Netcube Term köprüsü: kayıtlar programın şifreli deposunda durur, sayfa hiçbir şeyi tarayıcıya yazmaz.
// boot.js (program üretir) window.NETCUBE_HOST içinde dili, temayı ve kayıtları verir.
(function () {
  const host = window.NETCUBE_HOST;
  const post = m => window.chrome.webview.postMessage(m);
  const items = new Map((host.items || []).map(i => [i.id, i.json]));
  const JOB = /^job_\w{1,40}$/;

  function parse(json) { try { return JSON.parse(json); } catch (e) { return null; } }

  window.termStore = {
    getItem: k => (items.has(k) ? items.get(k) : null),
    setItem(k, v) { if (items.get(k) === v) return; items.set(k, v); post('s' + k + '\n' + v); },
    newJobId: () => 'job_' + Date.now().toString(36) + Math.random().toString(36).slice(2, 8),
    validJobId: id => JOB.test(id || ''),
    jobs: () => [...items.keys()].filter(k => JOB.test(k)).map(k => parse(items.get(k))).filter(j => j && j.snap).sort((a, b) => b.ts - a.ts),
    // Bir işin içeriği kaydedildikten sonra değişmez; yalnızca eklenen ve çıkarılanlar gönderilir.
    saveJobs(list) {
      const now = new Set(list.map(j => j.id));
      [...items.keys()].filter(k => JOB.test(k) && !now.has(k)).forEach(k => { items.delete(k); post('d' + k); });
      list.filter(j => !items.has(j.id)).forEach(j => window.termStore.setItem(j.id, JSON.stringify(j)));
    }
  };
  window.termCopy = text => post('c' + text);

  function theme(t) {
    document.body.classList.toggle('dark', t.dark);
    document.documentElement.style.colorScheme = t.dark ? 'dark' : 'light';
    Object.keys(t.vars).forEach(k => document.body.style.setProperty('--' + k, t.vars[k]));
  }

  // ---------- cihaz yedekleri ----------
  function put(card, c) {
    const id = card.dataset.device;
    state.configs[id] = c.text;
    delete card.dataset.detected;
    if (state.module === 'audit') autoDetectCard(card);
    else {
      const d = window.NETCUBE_AUDIT.detect(c.text), v = $('.vendor', card);
      if (v.value !== d.vendor) { v.value = d.vendor; v.dispatchEvent(new Event('change')); }
      if (d.version) $('.version', card).value = d.version;
    }
    const st = $('.config-status', card);
    st.textContent = c.name + ' · ' + window.summarizeConfig(window.parseConfig(c.text)); st.classList.add('loaded');
  }

  function load(m) {
    if (m.card) { const card = $$('.device-card').find(c => c.dataset.device === m.card); if (card) put(card, m.configs[0]); return; }
    setModule(m.module);
    if (m.module !== 'audit') setMode('live');
    applyDeviceCards(defaultDeviceCards(m.module === 'audit' ? 'audit' : 'main'));
    m.configs.slice(0, MAX_DEVICES).forEach((c, i) => {
      if (i >= deviceIds().length) addDevice(true);
      put($$('.device-card')[i], c);
    });
    applyCardVisibility(m.module);
    window.scrollTo(0, 0);
    if (m.module === 'audit') { analyzePlan(); $('#auditCard').scrollIntoView({ block: 'start' }); }
  }

  window.addEventListener('DOMContentLoaded', () => {
    theme(host.theme);
    document.addEventListener('click', e => { const b = e.target.closest('.backup-config'); if (b) post('p' + b.closest('.device-card').dataset.device); });
    window.chrome.webview.addEventListener('message', e => {
      const m = e.data;
      if (m.type === 'theme') theme(m.theme); else if (m.type === 'load') load(m);
    });
    post('r');
  });
})();
