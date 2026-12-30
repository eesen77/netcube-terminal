// Uygulama kılavuzu: üretilen komutları açıklamalı, sıralı adımlara böler. Belge okunur ve elle uygulanır;
// bu sayfa cihaza bağlanmaz, komut göndermez.
(function () {
  const EN = {};
  const L = (tr, en) => { EN[tr] = en; return tr; };
  const G = (re, title, why, titleEn, whyEn) => ({ re, title: L(title, titleEn), why: L(why, whyEn) });

  // Sıra önemlidir: ilk eşleşen kural kazanır. Yalnız bloğun ilk satırına (head) bakılır.
  const GROUPS = [
    G(/^(hostname|sysname|ip domain-name|service (timestamps|password)|banner|header |vtp )/i, 'Cihaz kimliği ve genel ayarlar',
      'Cihaz adını, kayıt zaman damgalarını ve giriş uyarısını ayarlar. Trafiği etkilemez.',
      'Device identity and general settings', 'Sets the device name, log timestamps and the login warning. Does not affect traffic.'),
    G(/^(aaa port-access|aaa authentication (dot1x|port-access)|aaa authorization network|aaa accounting (dot1x|network)|dot1x|authentication-profile|mac-access-profile|authentication mac-move|radius-server (dead|template|authorization)|aaa server radius|aaa group server radius|radius server|radius-server)/i, 'RADIUS ve 802.1X / MAC doğrulama',
      'Kullanıcı portlarında kimlik doğrulamayı RADIUS sunucusuna bağlar. RADIUS sunucusunda bu switch tanımlı değilse kullanıcılar ağa çıkamaz; önce tek portta deneyin.',
      'RADIUS and 802.1X / MAC authentication', 'Ties authentication on the user ports to the RADIUS server. If this switch is not defined on the RADIUS server, users lose network access; try one port first.'),
    G(/^(aaa|tacacs|hwtacacs|username|user |local-user|password |enable (secret|password)|no enable|domain |login )/i, 'Yönetici hesapları ve merkezi giriş',
      'Yönetici girişini yerel hesaba ve varsa merkezi sunucuya bağlar. Açık oturumunuzu kapatmadan ikinci bir oturumla girişi deneyin.',
      'Administrator accounts and central login', 'Ties administrator login to the local account and, if present, the central server. Test the login in a second session before closing the current one.'),
    G(/^((no |undo )?(ip ssh|ssh |telnet|telnet-server|stelnet|ip http|web-management|http|https-server|ftp|feature (ssh|telnet))|crypto key|console |line |user-interface|ip access-list|access-list|acl |ip authorized-managers)/i, 'Yönetim erişimi',
      'Cihaza yalnız şifreli bağlantıyla ve izin verilen ağdan girilmesini sağlar. İzinli ağ yanlış yazılırsa erişiminiz kesilir; konsol bağlantısını hazır tutun.',
      'Management access', 'Allows access only over encrypted connections and from the permitted network. If the permitted network is wrong you lose access; keep a console connection ready.'),
    G(/^((no |undo )?(ntp|ntp-service|sntp|timesync|logging|info-center|snmp-server|snmp-agent|snmpv3))/i, 'Saat, kayıt ve izleme',
      'Saat eşitlemesini, kayıtların merkezi sunucuya gönderilmesini ve SNMP izlemesini ayarlar. Trafiği etkilemez.',
      'Time, logging and monitoring', 'Sets time synchronisation, sending logs to the central server and SNMP monitoring. Does not affect traffic.'),
    G(/^(no )?(spanning-tree|stp|loop-protect)/i, 'Döngü koruması (spanning-tree)',
      'Ağda döngü oluşmasını engeller ve hangi switchin merkez (root) olacağını belirler. Değişiklik sırasında kısa bir kesinti olabilir.',
      'Loop protection (spanning-tree)', 'Prevents loops and decides which switch is the root. A short interruption is possible while it changes.'),
    G(/^(no )?(ip dhcp snooping|dhcp-snooping|dhcpv4-snooping|dhcp snooping|dhcp enable|ip arp inspection|arp-protect|arp |ip source-lockdown)/i, 'DHCP ve ARP koruması',
      'Yetkisiz DHCP sunucusunu ve adres taklidini engeller. Uplink portları güvenilir (trust) işaretlenmeden açılırsa istemciler adres alamaz.',
      'DHCP and ARP protection', 'Blocks rogue DHCP servers and address spoofing. If it is enabled before the uplinks are marked as trusted, clients cannot get an address.'),
    G(/^(ip dhcp (pool|excluded)|dhcp-server|ip pool)/i, 'DHCP sunucusu',
      'İstemcilere bu cihazdan adres dağıtır. Ağda başka DHCP sunucusu varsa çakışmaması için önce onu kapatın.',
      'DHCP server', 'Hands out addresses to clients from this device. If another DHCP server is on the network, turn it off first to avoid a conflict.'),
    G(/^(router |ospf|bgp|eigrp|(no |undo )?ip (route|routing|default-gateway|router-id)|ip route-static)/i, 'Yönlendirme',
      'Ağlar arası yolu belirler. Uygulamadan önce ve sonra yönlendirme tablosunu karşılaştırın.',
      'Routing', 'Decides the path between networks. Compare the routing table before and after applying.'),
    G(/^(crypto|ike|ipsec|interface tunnel)/i, 'VPN ve şifreleme',
      'Lokasyonlar arası şifreli tüneli kurar. Anahtar ve karşı uç adresi iki tarafta aynı olmalıdır.',
      'VPN and encryption', 'Builds the encrypted tunnel between sites. The key and peer addresses must match on both ends.'),
    G(/^(stackwise|switch \d+ |vpc |vsx|vsf|stack |css |dfs-group|feature )/i, 'Yığın ve yedeklilik',
      'Birden fazla cihazı tek cihaz gibi çalıştırır. Çoğu modelde yeniden başlatma gerekir; bakım penceresinde uygulayın.',
      'Stacking and redundancy', 'Makes several devices work as one. Most models need a restart; apply it in a maintenance window.'),
    G(/^(evpn|l2vpn|bridge-domain|interface (vxlan|nve))/i, 'VXLAN / EVPN',
      'VLAN’ı cihazlar arasında Layer 3 ağ üzerinden taşır. Önce loopback adreslerinin birbirine eriştiğini doğrulayın.',
      'VXLAN / EVPN', 'Carries the VLAN between devices over the Layer 3 network. First verify that the loopback addresses reach each other.'),
    G(/^interface (loopback|vlan|vlanif|mgmt)/i, 'IP arayüzleri',
      'Cihazın kendi IP adreslerini (yönetim, ağ geçidi, loopback) tanımlar. Adreslerin ağda boş olduğunu doğrulayın.',
      'IP interfaces', 'Defines the device’s own IP addresses (management, gateway, loopback). Check that the addresses are free.'),
    G(/^(vlan|name )/i, 'VLAN’lar',
      'VLAN’ları tanımlar. Port listesi içeren satırlar o portların VLAN’ını hemen değiştirir.',
      'VLANs', 'Defines the VLANs. Lines with a port list change the VLAN of those ports at once.'),
    G(/^(interface|default interface|trunk |port-group)/i, 'Portlar',
      'Port rollerini ve bağlantı ayarlarını yapar. Port numaralarını kendi kablolamanızla karşılaştırın; yanlış port seçilirse bağlı cihazın bağlantısı kesilir.',
      'Ports', 'Sets the port roles and link settings. Compare the port numbers with your own cabling; a wrong port disconnects the attached device.')
  ];
  // Sırası önemli olmayan türler ilk adımlarında toplanır
  GROUPS.forEach(g => { g.any = /^(Cihaz kimliği|Saat)/.test(g.title); });
  const OTHER = { title: L('Diğer ayarlar', 'Other settings'), why: L('Planın tamamlayıcı komutlarıdır. Uygulamadan önce satırları okuyun.', 'Supporting commands of the plan. Read the lines before applying.') };

  const ENTER = /^(configure terminal|conf t|system-view)$/i, LEAVE = /^(end|return)$/i;
  const VENDOR = {
    cisco: { enter: 'configure terminal', leave: 'end', save: 'copy running-config startup-config', backup: ['show running-config'] },
    aruba: { enter: 'configure terminal', leave: 'end', save: 'write memory', backup: ['show running-config'] },
    procurve: { enter: 'configure terminal', leave: 'exit', save: 'write memory', backup: ['show running-config'] },
    huawei: { enter: 'system-view', leave: 'return', save: 'save', backup: ['display current-configuration'] }
  };

  // Komutları sırasını bozmadan bloklara, ardışık aynı türden blokları tek adıma toplar
  function steps(text) {
    const blocks = []; let cur = null, notes = [], until = '';
    String(text || '').split(/\r?\n/).forEach(raw => {
      const line = raw.replace(/\s+$/, ''), t = line.trim();
      if (until) { cur.lines.push(line); if (t.endsWith(until)) until = ''; return; }
      if (!t) return;
      if (/^[!#;]/.test(t)) { const n = t.replace(/^[!#;\s=]+|[\s=]+$/g, ''); if (n && !/^(NETCUBE TERM|CANLI SİSTEM DELTA)|HARDENING BASELINE/.test(n)) { if (/^\s/.test(line) && cur) cur.lines.push(line); else notes.push(n); } return; }
      if (ENTER.test(t) || LEAVE.test(t)) return;
      const inner = /^\s/.test(line) || /^(quit|exit)$/i.test(t);
      if (inner && cur) { if (notes.length) { cur.notes.push(...notes); notes = []; } cur.lines.push(line); return; }
      cur = { head: t, lines: [line], notes }; notes = []; blocks.push(cur);
      const b = t.match(/^banner \S+ (\^C|\S)(.*)$/i) || t.match(/^header login information (\^)(.*)$/i); if (b && b[1] !== '"' && !b[2].endsWith(b[1])) until = b[1];
    });
    const out = [];
    blocks.forEach(b => {
      const g = GROUPS.find(x => x.re.test(b.head)) || OTHER; const last = g.any ? out.find(s => s.title === g.title) : out[out.length - 1];
      if (last && last.title === g.title) { last.lines.push(...b.lines); last.notes.push(...b.notes); }
      else out.push({ title: g.title, why: g.why, notes: b.notes.slice(), lines: b.lines.slice() });
    });
    if (notes.length && out.length) out[out.length - 1].notes.push(...notes);
    return out;
  }

  const fromFindings = (audit, sev) => audit.findings.filter(f => f.status === 'fail' && f.fixLines && f.fixLines.length)
    .map(f => ({ title: f.title, tag: sev[f.sev].label, why: f.why, found: f.detail, notes: f.fixLines.filter(l => /^\s*[!#;]\s*\S/.test(l)).map(l => l.replace(/^[\s!#;]+/, '')), lines: f.fixLines.filter(l => !/^\s*[!#;]\s*\S/.test(l)) }));

  function placeholders(list) { const s = new Set(); list.forEach(x => (x.lines.join('\n').match(/<[A-Z][A-Z0-9_]*>/g) || []).forEach(p => s.add(p))); return [...s]; }

  function build(p, solution) {
    const sev = window.NETCUBE_AUDIT.SEV; const seen = new Set();
    const devices = p.ids.map(id => {
      const info = p.devices[id], out = p.outputs[id], v = VENDOR[info.vendor] || VENDOR.cisco;
      if (!out || (solution === 'hardening' && id !== 'a') || (solution === 'audit' && !p.audits[id])) return null;
      const list = solution === 'audit' ? fromFindings(p.audits[id], sev) : steps(out.delta || out.full);
      const base = info.hostname || (p.facts && p.facts[id] && p.facts[id].hostname) || 'DEVICE-' + id.toUpperCase();
      let name = base; for (let i = 2; seen.has(name); i++) name = `${base} (${i})`; seen.add(name);
      return { id, name, model: [vendorName(info.vendor), info.model === name ? '' : info.model].filter(Boolean).join(' '), os: `${info.os || ''} ${/\d/.test(info.version || '') ? info.version : ''}`.trim(), v, steps: list, fill: placeholders(list), verify: out.verify || '', rollback: out.rollback || '' };
    }).filter(Boolean);
    return { title: p.definition.title, reason: p.definition.reason, risk: p.risk, notes: p.notes || [], devices, solution };
  }

  const T0 = {
    doc: L('Uygulama kılavuzu', 'Implementation guide'),
    lead: L('Bu belge komutları ve açıklamalarını içerir. Netcube Term cihazlara bağlanmadı ve hiçbir komut göndermedi; komutları ağınızdan sorumlu kişi uygular.', 'This document contains the commands and their explanations. Netcube Term did not connect to the devices and sent no commands; the person responsible for your network applies them.'),
    risk: L('Değişiklik riski', 'Change risk'), notes: L('Bu planın varsayımları ve uyarıları', 'Assumptions and warnings of this plan'),
    prep: L('Başlamadan önce', 'Before you start'), fill: L('Doldurulacak değerler', 'Values to fill in'),
    fillWhy: L('Komutlardaki <...> alanları bilerek boş bırakıldı. Her birini kendi değerinizle değiştirin; doldurmadan yapıştırmayın.', 'The <...> fields in the commands were left empty on purpose. Replace each one with your own value; do not paste before filling them in.'),
    value: L('Değeriniz', 'Your value'), field: L('Alan', 'Field'),
    apply: L('Uygulama adımları', 'Steps to apply'), found: L('Tespit', 'Found'), note: L('Not', 'Note'),
    order: L('Adımları verilen sırayla uygulayın. Her adımdan sonra hata mesajı olup olmadığına bakın; hata varsa sonraki adıma geçmeyin.', 'Apply the steps in the given order. Check for error messages after each step; if there is one, do not go on to the next step.'),
    enter: L('Yapılandırma moduna girin', 'Enter configuration mode'), leave: L('Yapılandırma modundan çıkın', 'Leave configuration mode'),
    verify: L('Doğrulama', 'Verification'), verifyWhy: L('Kaydetmeden önce sonucu kontrol edin.', 'Check the result before saving.'),
    save: L('Kalıcı olarak kaydedin', 'Save permanently'), saveWhy: L('Yalnız doğrulama başarılıysa çalıştırın. Kaydedilmeyen değişiklik yeniden başlatmada kaybolur.', 'Run this only if the verification succeeded. Unsaved changes are lost on a restart.'),
    back: L('Sorun olursa geri dönüş', 'Going back if there is a problem'),
    none: L('Bu cihaz için uygulanacak komut yok.', 'There are no commands to apply on this device.'),
    toc: L('Cihazlar', 'Devices'), empty: L('Kılavuz için önce plan üretin.', 'Create a plan first to get the guide.')
  };
  const PREP = [
    L('Değişiklik için uygun bir zaman seçin ve etkilenecek kişilere haber verin.', 'Choose a suitable time for the change and tell the people affected.'),
    L('Konsol kablosu ya da ikinci bir yönetim yolu hazır olsun.', 'Have a console cable or a second management path ready.'),
    L('Mevcut yapılandırmayı aşağıdaki komutla alıp bir dosyaya kaydedin.', 'Get the current configuration with the command below and save it to a file.'),
    L('Port numaralarını, VLAN ve IP değerlerini kendi ağınızla karşılaştırın.', 'Compare the port numbers, VLANs and IP values with your own network.'),
    L('Model ve yazılım sürümünün bu belgedekiyle aynı olduğunu doğrulayın.', 'Check that the model and software version match this document.')
  ];

  const esc = x => String(x).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  const mark = x => esc(x).replace(/&lt;[A-Z][A-Z0-9_]*&gt;/g, '<mark>$&</mark>');

  // t: çeviri işlevi. Panelde metin Türkçe bırakılır, sayfanın dil katmanı çevirir; indirilen belgede burada çevrilir.
  function html(d, t) {
    const code = lines => `<pre class="g-code">${mark(t(lines.join('\n')))}</pre>`;
    // Bazı modüllerin doğrulama ve geri dönüş bölümü komut değil, yazılı yönergedir
    const text = s => s.split('\n').filter(l => l.trim()).map(l => `<p>${esc(t(l))}</p>`).join('');
    const list = a => `<ul>${a.map(x => `<li>${esc(t(x))}</li>`).join('')}</ul>`;
    const levels = { 'YÜKSEK': 'high', 'ORTA': 'medium', 'DÜŞÜK': 'low' };
    const dev = x => {
      let n = 0; const step = (title, why, body, s) => `<section class="g-step"><h4><span class="g-no">${++n}</span><span>${esc(t(title))}</span>${s && s.tag ? `<em>${esc(t(s.tag))}</em>` : ''}</h4>${why ? `<p>${esc(t(why))}</p>` : ''}${body}</section>`;
      const first = step(T0.enter, '', code([x.v.enter]));
      const cmds = x.steps.map(s => step(s.title, s.why, (s.found ? `<p class="g-note"><b>${esc(t(T0.found))}</b> <span>${esc(t(s.found))}</span></p>` : '') + (s.notes.length ? list(s.notes) : '') + (s.lines.length ? code(s.lines) : ''), s));
      return `<article class="g-device"><h3>${esc(x.name)}</h3><p class="g-model">${esc([x.model, x.os].filter(Boolean).join(' · '))}</p>` + (!x.steps.length ? `<p>${esc(t(T0.none))}</p>` :
        `<h4 class="g-part">${esc(t(T0.prep))}</h4><ul class="g-check">${PREP.map(y => `<li>${esc(t(y))}</li>`).join('')}</ul>${code(x.v.backup)}`
        + (x.fill.length ? `<h4 class="g-part">${esc(t(T0.fill))}</h4><p>${esc(t(T0.fillWhy))}</p><table><thead><tr><th>${esc(t(T0.field))}</th><th>${esc(t(T0.value))}</th></tr></thead><tbody>${x.fill.map(f => `<tr><td><code>${esc(f)}</code></td><td></td></tr>`).join('')}</tbody></table>` : '')
        + `<h4 class="g-part">${esc(t(T0.apply))}</h4><p>${esc(t(T0.order))}</p>` + first + cmds.join('') + step(T0.leave, '', code([x.v.leave]))
        + (x.verify ? step(T0.verify, T0.verifyWhy, d.solution === 'campus' ? text(x.verify) : code(x.verify.split('\n'))) : '') + step(T0.save, T0.saveWhy, code([x.v.save]))
        + (x.rollback ? `<h4 class="g-part">${esc(t(T0.back))}</h4>${['campus', 'wan', 'hardening'].includes(d.solution) ? text(x.rollback) : code(x.rollback.split('\n'))}` : '')) + '</article>';
    };
    return `<div class="g-doc"><h2>${esc(t(d.title))}</h2><p>${esc(t(d.reason))}</p><p class="g-lead">${esc(t(T0.lead))}</p>`
      + (d.risk ? `<p class="g-risk ${levels[d.risk.level] || ''}"><b>${esc(t(T0.risk))}</b> <span>${esc(t(d.risk.level))}</span></p>${d.risk.rows.length ? list(d.risk.rows.map(r => r.m)) : ''}` : '')
      + (d.notes.length ? `<h4 class="g-part">${esc(t(T0.notes))}</h4>${list(d.notes)}` : '')
      + (d.devices.length ? d.devices.map(dev).join('') : `<p>${esc(t(T0.empty))}</p>`) + '</div>';
  }

  // Tek dosyalık, yazdırılabilir belge
  const CSS = `body{font:15px/1.55 "Segoe UI",Arial,sans-serif;color:#1d2327;background:#fff;max-width:860px;margin:32px auto;padding:0 24px}
h1{font-size:15px;font-weight:600;color:#5b6670;margin:0}h2{font-size:27px;line-height:1.25;margin:4px 0 12px}h3{font-size:21px;margin:0}h4{font-size:16px;margin:0 0 4px}
.g-lead{border:1px solid #cfd6db;padding:12px 14px;border-radius:6px}.g-risk span{font-weight:600}.g-risk.high span{color:#a3271c}.g-risk.medium span{color:#8a5a00}.g-risk.low span{color:#1f6b3a}
.g-device{margin-top:36px;padding-top:24px;border-top:2px solid #1d2327}.g-model{color:#5b6670;margin:2px 0 0}.g-part{margin:24px 0 6px;font-size:18px}
.g-step{margin:18px 0;break-inside:avoid-page}.g-step h4{display:flex;gap:10px;align-items:baseline}.g-no{min-width:24px;font-variant-numeric:tabular-nums;color:#5b6670}.g-step h4 em{font-style:normal;font-size:12px;border:1px solid #cfd6db;border-radius:4px;padding:1px 7px;color:#5b6670}
.g-step>p,.g-step>ul,.g-step>pre{margin-left:34px}.g-step p{margin-top:0;margin-bottom:6px}
pre{background:#f3f5f6;border:1px solid #dde2e5;border-radius:6px;padding:12px 14px;font:13px/1.5 Consolas,monospace;white-space:pre-wrap;overflow-wrap:anywhere;margin:8px 0}mark{background:#ffe9a8;color:inherit}
ul{padding-left:20px;margin:6px 0}.g-check{list-style:none;padding:0}.g-check li::before{content:"☐ "}table{border-collapse:collapse;width:100%}td,th{border:1px solid #cfd6db;padding:7px 9px;text-align:left}td:last-child{width:60%}footer{margin-top:40px;color:#5b6670;font-size:12px}
@media print{body{margin:0;max-width:none}.g-device+.g-device{break-before:page}pre{background:#fff}}`;
  function page(d) {
    const I = window.I18N, t = s => I.t(s); const day = new Intl.DateTimeFormat(I.locale(), { dateStyle: 'long' }).format(new Date());
    const title = `${t(T0.doc)} – ${t(d.title)}`;
    return `<!DOCTYPE html>\n<html lang="${I.lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>${esc(title)}</title><style>${CSS}</style></head><body><h1>${esc(t(T0.doc))} · ${esc(day)}</h1>${html(d, t)}<footer>Netcube Term</footer></body></html>\n`;
  }

  function download() {
    if (!state.plan) return false;
    const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([page(build(state.plan, state.solution))], { type: 'text/html' }));
    a.download = `${window.I18N.lang === 'en' ? 'implementation-guide' : 'uygulama-kilavuzu'}-${state.solution}-${new Date().toISOString().slice(0, 10)}.html`;
    document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 60000);
    return true;
  }

  window.NETCUBE_GUIDE = { build, html, page, steps, download, en: EN };
})();
