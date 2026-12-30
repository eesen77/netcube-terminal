// Aruba ProCurve / ArubaOS-Switch (AOS-S): 2530, 2540, 2620, 2920, 2930, 3810, 5400R.
// Sözdizimi AOS-CX'ten tamamen farklıdır: portlar VLAN altında untagged/tagged olarak listelenir,
// güvenlik ayarları port listesiyle küresel olarak yazılır. Kaynak: HPE ArubaOS-Switch 16.05 kılavuzları.
(function () {
  const NL = '\n';
  const RE = {
    head: /^\s*;.*Configuration Editor/m,
    member: /^\s+(?:untagged|tagged)\s+(?:Trk)?[A-Z]?\d/mi
  };
  const EN = {};
  const L = (tr, en) => { EN[tr] = en; return tr; };

  // "1-10,A1-A4,1/1-1/24,Trk1" → tek tek portlar
  function expandPorts(list) {
    const out = [];
    String(list || '').replace(/ethernet/gi, ' ').split(/[,\s]+/).filter(Boolean).forEach(tok => {
      const m = tok.match(/^((?:\d+\/)?[A-Za-z]*)(\d+)-((?:\d+\/)?[A-Za-z]*)(\d+)$/);
      if (m && m[1].toLowerCase() === m[3].toLowerCase() && Number(m[4]) >= Number(m[2]) && Number(m[4]) - Number(m[2]) < 512) {
        for (let i = Number(m[2]); i <= Number(m[4]); i++) out.push((m[1] + i).toUpperCase());
      } else if (/^(?:\d+\/)?[A-Za-z]*\d+$/.test(tok)) out.push(tok.toUpperCase());
    });
    return out;
  }

  // VLAN üyeliklerinden port rolleri: yalnız untagged (ve ses VLAN'ı tagged) = erişim, başka tagged VLAN = uplink
  function portMap(blocks) {
    const ports = new Map(); const get = p => { if (!ports.has(p)) ports.set(p, { untagged: 0, tagged: [] }); return ports.get(p); };
    const voice = new Set();
    blocks.forEach(b => {
      const m = b.head.match(/^vlan\s+(\d+)$/i); if (!m) return; const id = Number(m[1]);
      b.body.forEach(l => {
        let x;
        if (/^voice$/i.test(l)) voice.add(id);
        else if ((x = l.match(/^untagged\s+(.+)$/i))) expandPorts(x[1]).forEach(p => { get(p).untagged = id; });
        else if ((x = l.match(/^tagged\s+(.+)$/i))) expandPorts(x[1]).forEach(p => get(p).tagged.push(id));
      });
    });
    const off = new Set();
    blocks.forEach(b => { const m = b.head.match(/^interface\s+(\S+)$/i); if (m && b.body.some(l => /^disable$/i.test(l))) expandPorts(m[1]).forEach(p => off.add(p)); });
    const access = [], trunk = [];
    ports.forEach((v, name) => {
      if (off.has(name)) return;
      (/^TRK/.test(name) || v.tagged.some(t => !voice.has(t)) ? trunk : access).push({ name, ...v });
    });
    return { access, trunk };
  }

  function routed(blocks) {
    const ips = blocks.filter(b => /^vlan\s+\d+$/i.test(b.head) && b.body.some(l => /^ip address\s+\d/i.test(l))).length;
    return blocks.some(b => /^ip routing$/i.test(b.head)) && ips >= 2;
  }

  // ---------- denetim kuralları ----------
  const D = [
    L('config metninde ip ssh satırı yok; "show ip ssh" ile doğrulayın', 'no ip ssh line in the config text; verify with "show ip ssh"'),
    L('telnet-server varsayılan olarak açıktır', 'telnet-server is on by default'),
    L('şifresiz web yönetimi kapatılmamış', 'plaintext web management is not turned off'),
    L('düz metin ya da SHA-1 parola satırı', 'plaintext or SHA-1 password line'),
    L('spanning-tree kapalı (bu ailede varsayılan)', 'spanning-tree is off (the default on this family)')
  ];
  function rules(RULES, h) {
    const { ok, bad } = h;
    const portsOf = (c, re) => { const s = new Set(); c.lines.forEach(l => { const m = l.match(re); if (m) expandPorts(m[1]).forEach(p => s.add(p)); }); return s; };
    const acc = '<ACCESS_PORTS>', upl = '<UPLINK_PORTS>', vl = '<VLAN_LIST>';
    const P = {
      H01: { test: c => c.any(/^no ip ssh$/i) ? bad('no ip ssh') : c.any(/^ip ssh\b/i) ? ok() : bad(D[0], 'low'),
        fix: () => ['crypto key generate ssh', 'ip ssh'] },
      H02: { test: c => c.any(/^no telnet-server$/i) ? ok() : bad(D[1]), fix: () => [N_KEY, 'ip ssh', 'no telnet-server'] },
      H03: { test: c => c.any(/^no web-management$/i) || c.any(/^no web-management plaintext$/i) ? ok() : bad(D[2]), fix: () => ['no web-management'] },
      H04: { test: c => c.any(/^aaa authentication (?:ssh|login|default|console)\b.*\b(?:radius|tacacs)/i),
        fix: () => ['aaa authentication ssh login <tacacs|radius> local', 'aaa authentication ssh enable <tacacs|radius> local', 'aaa accounting exec start-stop <tacacs|radius>'] },
      H05: { test: c => c.any(/^(?:radius-server host|tacacs-server host)\s/i), fix: c => radiusHosts(c.p.radius) },
      H06: { test: c => { if (!c.any(/^password (?:manager|operator)\b/i)) return null; return c.any(/^password (?:manager|operator)\b.*\b(?:plaintext|sha-?1)\b/i) ? bad(D[3]) : ok(); },
        fix: () => ['password manager user-name <ADMIN> sha256 <SHA256_HASH>'] },
      H08: { test: c => c.any(/^console (?:inactivity-timer|idle-timeout)\s+[1-9]/i), fix: () => ['console inactivity-timer 10'] },
      H09: { test: c => c.any(/^ip authorized-managers\s+\d/i), fix: c => [`ip authorized-managers ${c.p.adminIp || '<ADMIN_NET>'} ${c.p.mask || '<MASK>'} access manager`] },
      H10: { test: c => c.any(/^banner motd\b/i), fix: () => ['banner motd #', 'Yetkisiz erisim yasaktir. Tum islemler kaydedilir.', '#'] },
      H11: { test: c => { const n = ntpCount(c); return n >= 2 ? ok(`${n} sunucu`) : bad(`${n} sunucu tanımlı`); }, fix: c => ntpLines(c.p.ntp) },
      H12: { test: c => c.any(/^(?:ntp authentication key-id\s|sntp authentication\b)/i),
        fix: () => ['ntp authentication key-id 1 authentication-mode sha1 key-value <NTP_KEY> trusted', 'ntp server <NTP_1> key 1'] },
      H13: { test: c => c.any(/^logging\s+\d{1,3}(?:\.\d{1,3}){3}/i), fix: c => [`logging ${c.p.syslog || '<SYSLOG_IP>'}`] },
      H15: { test: c => { const n = communities(c); if (!n) return ok(); const weak = c.any(/^snmp-server community\s+"?(?:public|private)"?/i); return bad(`${n} community tanımı${weak ? ' (varsayılan public/private)' : ''}`, weak ? 'critical' : 'high'); },
        fix: c => (c.any(/^snmp-server community\s+"?public"?/i) ? ['no snmp-server community public'] : ['no snmp-server community <COMMUNITY_NAME>']) },
      H16: { test: c => { if (!communities(c) && !c.any(/^snmpv3\s/i)) return null; return c.any(/^snmpv3 enable$/i) && c.any(/^snmpv3 user\s/i); }, fix: () => snmpLines() },
      L01: { test: c => c.any(/^spanning-tree$/i) || c.any(/^spanning-tree mode\s/i) ? ok() : bad(D[4], 'high'), fix: () => ['spanning-tree'] },
      L02: { test: c => c.any(/^spanning-tree\s.*bpdu-protection$/i), fix: () => [`spanning-tree ${acc} admin-edge-port`, `spanning-tree ${acc} bpdu-protection`] },
      L03: { test: c => c.any(/^spanning-tree\s.*(?:root-guard|loop-guard)$/i) || c.any(/^loop-protect\s+\S/i), fix: () => [`loop-protect ${acc}`] },
      L04: { test: c => c.any(/^dhcp-snooping$/i) && c.any(/^dhcp-snooping vlan\s/i), fix: () => [`dhcp-snooping trust ${upl}`, `dhcp-snooping vlan ${vl}`, 'dhcp-snooping'] },
      L05: { test: c => c.any(/^arp-protect$/i) && c.any(/^arp-protect vlan\s/i), fix: () => [`arp-protect trust ${upl}`, `arp-protect vlan ${vl}`, 'arp-protect'] },
      L06: { test: c => c.any(/^ip source-lockdown\b/i), fix: () => [`ip source-lockdown ${acc}`] },
      L07: { test: c => c.any(/^(?:rate-limit (?:bcast|mcast) in|broadcast-limit\s+[1-9])/i) || c.any(/^fault-finder broadcast-storm\b/i), fix: () => [`interface ${acc} rate-limit bcast in percent 10`] },
      L10: { test: c => { const n = c.trunkPorts.filter(p => p.untagged === 1).length; return n ? bad(`${n} trunk'ta native VLAN ayarlanmamış`) : c.trunkPorts.length ? ok() : null; },
        fix: () => ['vlan 999', '   name "BLACKHOLE_NATIVE"', `   untagged ${upl}`, '   exit'] },
      D01: { test: c => c.any(/^aaa port-access authenticator active$/i) || c.any(/^aaa port-access mac-based\s+\S*\d/i), fix: () => ['aaa port-access authenticator active'] },
      D02: { test: c => c.any(/^aaa authentication port-access (?:eap|chap)-radius/i), fix: () => ['aaa authentication port-access eap-radius', 'aaa accounting network start-stop radius'] },
      D03: { test: c => { const n = radiusCount(c); return n >= 2 ? ok(`${n} sunucu`) : bad(`${n} sunucu tanımlı`, n ? 'medium' : 'high'); }, fix: c => radiusHosts(c.p.radius) },
      D04: { test: c => c.any(/^radius-server (?:dead-time\s|tracking\b)/i), fix: () => ['radius-server dead-time 5'] },
      D05: { test: c => c.any(/^radius-server host\s.*\bdyn-authorization\b/i), fix: c => [`radius-server host ${(c.p.radius && c.p.radius[0]) || '<RADIUS_IP>'} dyn-authorization`] },
      D06: { test: c => {
        const on = new Set([...portsOf(c, /^aaa port-access authenticator\s+(\S*\d\S*)/i), ...portsOf(c, /^aaa port-access mac-based\s+(\S*\d\S*)/i)]);
        const total = Math.max(c.accessPorts.length, on.size); if (!total) return bad('erişim portu tanımı bulunamadı');
        const pc = Math.round(on.size / total * 100); return pc >= 90 ? ok(`${on.size}/${total} port (%${pc})`) : bad(`${on.size}/${total} erişim portunda (%${pc})`, pc ? 'medium' : 'high');
      }, fix: () => [`aaa port-access authenticator ${acc}`, 'aaa port-access authenticator active'] },
      D07: { test: c => c.any(/^aaa port-access mac-based\s+\S*\d/i), fix: () => [`aaa port-access mac-based ${acc}`] },
      D08: { test: c => c.any(/^aaa port-access\s.*\b(?:client-limit|addr-limit)\s/i), fix: () => [`aaa port-access authenticator ${acc} client-limit 2`, `aaa port-access mac-based ${acc} addr-limit 2`] },
      D09: { test: c => c.any(/^aaa port-access\s.*\bcritical-auth\b/i), fix: () => [`aaa port-access ${acc} critical-auth data-vlan <CRITICAL_VLAN>`] },
      D10: { test: c => c.any(/^aaa port-access\s.*\breauth-period\s+[1-9]/i), fix: () => [`aaa port-access authenticator ${acc} reauth-period 28800`, `aaa port-access mac-based ${acc} reauth-period 28800`] },
      R01: { test: c => c.parsed.ospf ? c.any(/^ip ospf\s.*(?:md5-auth-key-chain|authentication-key)\b/i) : null, fix: () => ['vlan <VLAN_ID>', '   ip ospf md5-auth-key-chain <KEY_CHAIN>', '   exit'] },
      R02: { test: c => c.parsed.ospf ? c.any(/^ip ospf\s(?:.*\s)?passive\b/i) : null, fix: () => ['vlan <USER_VLAN>', '   ip ospf passive', '   exit'] }
    };
    RULES.forEach(r => { r.test.procurve = P[r.id] ? P[r.id].test : () => null; if (P[r.id]) (r.fix = r.fix || {}).procurve = P[r.id].fix; });
    function communities(c) { return c.count(/^snmp-server community\s/i); }
    function ntpCount(c) { return c.count(/^ntp server\s+\S/i) + c.count(/^sntp server\s+(?:priority\s+\d+\s+)?\S/i); }
    function radiusCount(c) { const s = new Set(); c.lines.forEach(l => { const m = l.match(/^radius-server host\s+(\S+)/i); if (m) s.add(m[1]); }); return s.size; }
  }

  const VERIFY = {
    hardening: ['show ip ssh', 'show authentication', 'show ip authorized-managers', 'show ntp status', 'show logging -r', 'show snmpv3 user'],
    l2: ['show spanning-tree', 'show spanning-tree bpdu-protection', 'show dhcp-snooping', 'show arp-protect', 'show ip source-lockdown status', 'show vlans'],
    dot1x: ['show port-access authenticator', 'show port-access mac-based clients', 'show radius'],
    routing: ['show ip route', 'show ip ospf neighbor'], vpn: []
  };
  const ROLLBACK = ['; Uygulamadan ÖNCE yedek alın:', 'copy running-config tftp <TFTP_IP> pre-change.cfg', 'write memory', '',
    '; Uygulama sırasında "write memory" ÇALIŞTIRMAYIN. Sorun olursa kaydedilmiş config ile yeniden başlatın:', 'boot system flash primary', '; "Do you want to save current configuration" sorusuna n (hayır) yanıtı verin', '',
    '; Doğrulama başarılıysa değişikliği kalıcı yapın:', 'write memory'].join(NL);

  // ---------- ortak bloklar ----------
  L('; Uygulamadan ÖNCE yedek alın:', '; Take a backup BEFORE applying:');
  L('; Uygulama sırasında "write memory" ÇALIŞTIRMAYIN. Sorun olursa kaydedilmiş config ile yeniden başlatın:', '; Do NOT run "write memory" while applying. If there is a problem, restart with the saved config:');
  L('; "Do you want to save current configuration" sorusuna n (hayır) yanıtı verin', '; Answer n (no) to "Do you want to save current configuration"');
  L('; Doğrulama başarılıysa değişikliği kalıcı yapın:', '; If the verification succeeds, make the change permanent:');
  const list = a => (a && a.length ? a : null);
  const radiusHosts = ips => (list(ips) || ['<RADIUS_IP_1>', '<RADIUS_IP_2>']).map(ip => `radius-server host ${ip} key "<RADIUS_SECRET>"`);
  const ntpLines = ips => ['timesync ntp', 'ntp unicast', ...(list(ips) || ['<NTP_1>', '<NTP_2>']).map(ip => `ntp server ${ip} iburst`), 'ntp enable'];
  const snmpLines = () => ['snmpv3 enable', 'snmpv3 user "<SNMPV3_USER>" auth sha <AUTH_FROM_VAULT> priv aes <PRIV_FROM_VAULT>', 'snmpv3 group managerpriv user "<SNMPV3_USER>" sec-model ver3'];
  const N_SNMP = L('; snmpv3 enable komutu etkileşimlidir: ilk kullanıcı için parola sorar', '; the snmpv3 enable command is interactive: it asks for a password for the initial user');
  const N_KEY = L('; SSH anahtarı yoksa önce "crypto key generate ssh" çalıştırın', '; If there is no SSH key, run "crypto key generate ssh" first');
  const N_LOCK = L('; Yönetim ağınız listede değilse erişiminiz kesilir; konsol açıkken uygulayın', '; If your management network is not in the list you lose access; apply with the console open');
  const N_GW = L('; ip routing açıkken ip default-gateway kullanılmaz; varsayılan rota yoksa ip route 0.0.0.0/0 ekleyin', '; With ip routing on, ip default-gateway is not used; add ip route 0.0.0.0/0 if there is no default route');
  const N_ORDER = L('; Doğrulama sırası (önce 802.1X, sonra MAC) 16.08 ve üzerinde "aaa port-access <PORTS> auth-order" ile ayarlanır', '; The authentication order (802.1X first, then MAC) is set with "aaa port-access <PORTS> auth-order" on 16.08 and later');
  const N_TAC = L('; TACACS+ sunucuları RADIUS ile aynı IP\'lerde varsayıldı; gerçek adresleri ve anahtarı girin. Yerel yönetici hesabı yedek olarak kalır', '; The TACACS+ servers are assumed to share the RADIUS IPs; enter the real addresses and key. The local manager account stays as the fallback');

  function tacacs(ips) {
    ips = (list(ips) || ['<TACACS_IP>']).slice(0, 2);
    return [...ips.map(ip => `tacacs-server host ${ip} key "<TACACS_KEY>"`), 'aaa authentication ssh login tacacs local', 'aaa authentication ssh enable tacacs local', 'aaa accounting exec start-stop tacacs', N_TAC];
  }

  function manage(o) {
    return [N_KEY, 'ip ssh', 'no telnet-server', 'no web-management', 'console inactivity-timer 10', 'password manager user-name "breakglass" plaintext <LOCAL_SECRET_FROM_VAULT>',
      ...ntpLines(o.ntp), `logging ${o.syslog}`, 'logging severity warning', N_SNMP, ...snmpLines(), 'no snmp-server community public', N_LOCK, `ip authorized-managers ${o.adminIp} ${o.adminMask} access manager`];
  }

  function hardening(o) {
    return [L('; NETCUBE TERM — ARUBAOS-SWITCH (PROCURVE) HARDENING BASELINE', '; NETCUBE TERM — ARUBAOS-SWITCH (PROCURVE) HARDENING BASELINE'), `hostname "${o.hostname}"`,
      `vlan ${o.vlan}`, '   name "MANAGEMENT"', `   ip address ${o.mgmt}`, '   exit', `ip default-gateway ${o.gateway}`, ...manage(o),
      'spanning-tree', `spanning-tree <ACCESS_PORTS> admin-edge-port`, 'spanning-tree <ACCESS_PORTS> bpdu-protection',
      'dhcp-snooping trust <UPLINK_PORTS>', 'dhcp-snooping vlan <VLAN_LIST>', 'dhcp-snooping',
      'banner motd #', 'Unauthorized access is prohibited and logged.', '#'].join(NL);
  }
  const hardeningVerify = [...VERIFY.hardening, ...VERIFY.l2.slice(0, 3)].join(NL);

  function dot1x(ports, radius) {
    return [...radiusHosts(radius), ...(list(radius) || ['<RADIUS_IP>']).map(ip => `radius-server host ${ip} dyn-authorization`), 'radius-server dead-time 5',
      'aaa authentication port-access eap-radius', 'aaa accounting network start-stop radius',
      `aaa port-access authenticator ${ports}`, `aaa port-access authenticator ${ports} client-limit 2`, `aaa port-access authenticator ${ports} reauth-period 28800`,
      `aaa port-access mac-based ${ports}`, `aaa port-access mac-based ${ports} addr-limit 2`, `aaa port-access mac-based ${ports} reauth-period 28800`,
      `aaa port-access ${ports} critical-auth data-vlan <CRITICAL_VLAN>`, N_ORDER, 'aaa port-access authenticator active'];
  }

  function security(radius) {
    return {
      delta: ['configure terminal', ...dot1x('5', radius), 'spanning-tree 5 admin-edge-port', 'spanning-tree 5 bpdu-protection'].join(NL),
      verify: ['show radius', 'show port-access authenticator 5', 'show port-access mac-based 5 clients', 'show port-access config'].join(NL),
      rollback: ['configure terminal', 'no aaa port-access authenticator 5', 'no aaa port-access mac-based 5', 'no aaa port-access 5 critical-auth data-vlan <CRITICAL_VLAN>'].join(NL)
    };
  }

  // ---------- yönlendirme: noktadan noktaya bağlantılar kendi transit VLAN'ında ----------
  const transit = l => 3900 + Number(String(l.id).replace(/\D/g, ''));
  const has = (c, id, re) => re.test((c.ctx.devs && c.ctx.devs[id] && c.ctx.devs[id].config) || '');
  const N_TRANSIT = L('; Bu ailede bağlantı adresi porta değil VLAN\'a verilir; transit VLAN numaralarının boş olduğunu doğrulayın', '; On this family the link address goes on a VLAN, not on the port; check that the transit VLAN numbers are free');

  const N_TEXT = [
    L('; Duyurulacak her kullanıcı VLAN\'ında çalıştırın', '; Run in every user VLAN that is to be advertised'),
    L('; Port numaralarını model ve modül yerleşimine göre doğrulayın', '; Check the port numbers against your model and module layout'),
    L('; Stack (VSF ya da arka panel) önce kurulmalıdır; üye numaralarını "show vsf" / "show stacking" ile doğrulayın', '; Build the stack (VSF or backplane) first; check the member numbers with "show vsf" / "show stacking"'),
    L('; Varsayılan mod MSTP\'dir; Cisco PVST+ ile birlikte çalışacaksa model desteğini ve modu ayrıca doğrulayın', '; The default mode is MSTP; if it must work with Cisco PVST+, check model support and the mode separately')
  ];
  function fabric(protocol, id, c) {
    const P = c.ctx.P; const routing = has(c, id, /^ip routing$/m) ? [] : [N_GW, 'ip routing'];
    if (protocol === 'static') {
      const r = `ip route ${P.target} ${P.targetMask} ${P.nextHop}`;
      return { delta: ['configure terminal', ...routing, r].join(NL), verify: ['show ip route', `ping ${P.nextHop}`].join(NL), rollback: ['configure terminal', `no ${r}`].join(NL) };
    }
    if (protocol !== 'ospf') return null;
    const links = c.ctx.topo.linksOf(id);
    const rid = has(c, id, /^ip router-id\s/m) ? [] : [`ip router-id ${c.ip}`];
    return {
      delta: ['configure terminal', ...routing, ...rid, 'router ospf', '   area backbone', '   enable', '   exit', N_TRANSIT,
        ...links.flatMap(l => [`vlan ${transit(l)}`, `   name "${l.id}"`, `   untagged ${l.localPort}`, `   ip address ${l.localIp}/30`, '   ip ospf area backbone', '   exit']),
        N_TEXT[0], 'vlan <USER_VLAN>', '   ip ospf area backbone', '   ip ospf passive', '   exit'].join(NL),
      verify: ['show ip ospf neighbor', 'show ip ospf interface', 'show ip route ospf'].join(NL),
      rollback: ['configure terminal', ...links.map(l => `no vlan ${transit(l)}`), ...(has(c, id, /^router ospf/m) ? [] : ['no router ospf'])].join(NL)
    };
  }

  // ---------- campus ----------
  const uplinks = d => (((window.NETCUBE_DEVICES || []).find(x => x.vendor === 'procurve' && x.model === d.model) || {}).uplinks || []);
  const modular = m => /^54/.test(m || '');
  function uplink(d, n) { const p = uplinks(d)[n.slot - 1] || (d.ports || 48) + n.slot; return d.stack > 1 ? `${n.mem}/${p}` : String(p); }
  const down = (model, n) => (modular(model) ? `A${n}` : String(n));
  const inter = model => (modular(model) ? ['A23', 'A24'] : /-24/.test(model || '') ? ['23', '24'] : ['47', '48']);
  const stackable = m => /^(?:2920|2930|3810)/.test(m || '');

  function campus(d, inv, h) {
    const f = inv.f; const mine = h.links(d); const core = d.role === 'core'; const ups = mine.map(l => (core ? l.cPort : l.aPort));
    const mg = inv.vlans.find(h.isMgmt) || inv.vlans.at(-1); const users = inv.vlans.filter(v => !h.isMgmt(v)); const ids = users.map(v => v.id);
    const out = [`; ===== ${d.hostname} · ${d.model} · AOS-S${d.stack > 1 ? ` · ${d.stack} üyeli stack` : ''} =====`, N_TEXT[1], `hostname "${d.hostname}"`];
    if (d.stack > 1) out.push(N_TEXT[2]);
    if (f.hardening) out.push(...manage(h.params)); else out.push(N_KEY, 'ip ssh', 'no telnet-server');
    if (f.tacacs) out.push(...tacacs(h.radius));
    // LAG
    let trunks = ups.slice();
    if (!core && inv.virt && ups.length > 1) { out.push(`trunk ${ups.join(',')} trk1 lacp`); trunks = ['Trk1']; }
    const isInter = core && inv.interlink && (d === inv.interlink.a || d === inv.interlink.b);
    if (isInter) { out.push(`trunk ${inter(d.model).join(',')} trk10 lacp`); trunks.push('Trk10'); }
    const T = trunks.join(',');
    out.push(N_TEXT[3],
      'spanning-tree', `spanning-tree priority ${core ? (d.idx === 0 ? 0 : d.idx === 1 ? 1 : 8) : 8}`);
    // erişim portları
    const n = d.ports; const mem = Array.from({ length: d.stack > 1 ? d.stack : 1 }, (_, i) => i + 1);
    const rng = (a, b) => mem.map(m => (d.stack > 1 ? `${m}/${a}-${m}/${b}` : `${a}-${b}`)).join(',');
    const userEnd = Math.floor(n / 2); const voice = users.find(v => /VOICE|SES/i.test(v.name)); const data = users.filter(v => v !== voice);
    const v1 = data[0] || users[0] || mg; const v2 = data[1] || v1; const A1 = core ? '' : rng(1, userEnd), A2 = core ? '' : rng(userEnd + 1, n - 4), all = core ? '' : rng(1, n - 4);
    const gw = core; const vr = gw && inv.fhrp !== 'none' && inv.cores.length > 1;
    if (gw) out.push('ip routing');
    if (gw && f.ospf) out.push(`ip router-id ${h.ip(d.mgmt)}`, 'router ospf', '   area backbone', '   enable', '   exit');
    if (vr) out.push('router vrrp', '   ipv4 enable', '   exit');
    inv.vlans.forEach(v => {
      out.push(`vlan ${v.id}`, `   name "${v.name}"`);
      if (v === voice) out.push('   voice');
      if (!core) {
        const un = v === v1 && v1 === v2 ? all : v === v1 ? A1 : v === v2 ? A2 : '';
        if (un) out.push(`   untagged ${un}`);
      }
      const tag = [v === voice && A1 ? A1 : '', T].filter(Boolean).join(','); if (tag) out.push(`   tagged ${tag}`);
      if (gw) {
        const m = h.isMgmt(v); const vip = m ? h.mgmtAddr(1) : h.gwAddr(v.id, 1); out.push(`   ip address ${m ? d.mgmt : vr ? h.gwAddr(v.id, d.idx + 2) : vip}`);
        if (f.ospf) out.push('   ip ospf area backbone', '   ip ospf passive');
        if (vr) out.push(`   vrrp vrid ${v.id % 255 || 1}`, `      virtual-ip-address ${h.ip(vip)}`, `      priority ${d.idx === 0 ? 110 : 100}`, '      enable', '      exit');
      } else if (v === mg) out.push(`   ip address ${d.mgmt}`);
      out.push('   exit');
    });
    // Cisco üreticinin trunk'ları native VLAN 1 bırakır; diğerleri 999 kullanır
    const peers = mine.map(l => (core ? l.access : l.core).vendor);
    if (T && !peers.includes('cisco')) out.push('vlan 999', '   name "BLACKHOLE_NATIVE"', `   untagged ${T}`, '   exit');
    if (core) {
      if (f.dhcp && d.idx === 0) {
        out.push('; DHCP sunucusu bu core üzerinde (sanal gateway adresiyle)');
        users.forEach(v => { const g = h.gwAddr(v.id, 1); const ni = h.net(g); const b = h.ip(g).split('.').slice(0, 3).join('.'); out.push(`dhcp-server pool VLAN${v.id}`, `   network ${ni.net} ${ni.mask}`, `   range ${b}.11 ${b}.250`, `   default-router ${h.ip(g)}`, '   dns-server <DNS_IP>', '   exit', `vlan ${v.id}`, '   dhcp-server', '   exit'); });
        out.push('dhcp-server enable');
      }
      if (f.defaultRoute) out.push(`ip route 0.0.0.0 0.0.0.0 ${f.defaultRoute}`);
      return out.join(NL);
    }
    out.push(`ip default-gateway ${h.ip(h.mgmtAddr(1))}`, `spanning-tree ${all} admin-edge-port`, `spanning-tree ${all} bpdu-protection`, `interface ${rng(n - 3, n)}`, '   name "UNUSED"', '   disable', '   exit');
    if (f.l2sec && ids.length) out.push(`dhcp-snooping trust ${T}`, ...ids.map(i => `dhcp-snooping vlan ${i}`), 'dhcp-snooping', `arp-protect trust ${T}`, ...ids.map(i => `arp-protect vlan ${i}`), 'arp-protect', `ip source-lockdown ${all}`);
    if (f.dot1x) out.push(...dot1x(all, h.radius));
    return out.join(NL);
  }

  function sample(host, lo) {
    return `; J9773A Configuration Editor; Created on release #YA.16.10.0009\nhostname "${host}"\nsnmp-server community "public" unrestricted\nvlan 1\n   name "DEFAULT_VLAN"\n   no untagged 1-20\n   untagged 21-28\n   ip address dhcp-bootp\n   exit\nvlan 10\n   name "USERS"\n   untagged 1-20\n   tagged 25-28\n   ip address ${lo.replace(/^10\.255\.0\./, '10.10.0.')} 255.255.255.0\n   exit\nspanning-tree`;
  }

  window.NETCUBE_PROCURVE = { is: t => RE.head.test(t) || RE.member.test(t), expandPorts, portMap, routed, rules, VERIFY, ROLLBACK, tacacs, tacacsVerify: ['show tacacs', 'show authentication'], hardening, hardeningVerify, security, fabric, campus, sample, uplink, down, inter, stackable, en: EN };
})();
