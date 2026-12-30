using System.Collections.Generic;
using System.Linq;

namespace NetcubeTerm.Core
{
    /// <summary>Ready-made commands per vendor. Names are translated when a pack is added.</summary>
    public static class CommandPacks
    {
        public static readonly (string vendor, (string name, string text)[] commands)[] All =
        {
            ("Cisco", new[]
            {
                ("Sürüm ve çalışma süresi", "show version"), ("Port durumu", "show interfaces status"), ("IP arayüzleri", "show ip interface brief"), ("VLAN listesi", "show vlan brief"),
                ("MAC tablosu", "show mac address-table"), ("MAC adresini bul", "show mac address-table address {mac}"), ("ARP tablosu", "show ip arp"), ("Komşu cihazlar", "show cdp neighbors detail"),
                ("Yönlendirme tablosu", "show ip route"), ("Son kayıtlar", "show logging"), ("İşlemci kullanımı", "show processes cpu sorted"), ("Port hataları", "show interfaces counters errors"),
                ("PoE durumu", "show power inline"), ("Donanım ve seri no", "show inventory"), ("Port yapılandırması", "show running-config interface {port}"),
                ("Porta açıklama yaz", "configure terminal\ninterface {port}\ndescription {description}\nend"), ("Porta VLAN ver", "configure terminal\ninterface {port}\nswitchport mode access\nswitchport access vlan {vlan}\nend"), ("Yapılandırmayı kaydet", "write memory"),
            }),
            ("Aruba CX", new[]
            {
                ("Sürüm ve çalışma süresi", "show version"), ("Port durumu", "show interface brief"), ("VLAN listesi", "show vlan"), ("MAC tablosu", "show mac-address-table"), ("ARP tablosu", "show arp"),
                ("Komşu cihazlar", "show lldp neighbor-info"), ("Yönlendirme tablosu", "show ip route"), ("Son kayıtlar", "show events -r"), ("İşlemci kullanımı", "show system resource-utilization"),
                ("PoE durumu", "show power-over-ethernet"), ("Donanım ve seri no", "show system"), ("Port yapılandırması", "show running-config interface {port}"),
                ("Porta açıklama yaz", "configure terminal\ninterface {port}\ndescription {description}\nend"), ("Porta VLAN ver", "configure terminal\ninterface {port}\nvlan access {vlan}\nend"), ("Yapılandırmayı kaydet", "write memory"),
            }),
            ("Huawei", new[]
            {
                ("Sürüm ve çalışma süresi", "display version"), ("Port durumu", "display interface brief"), ("IP arayüzleri", "display ip interface brief"), ("VLAN listesi", "display vlan"), ("MAC tablosu", "display mac-address"),
                ("MAC adresini bul", "display mac-address {mac}"), ("ARP tablosu", "display arp"), ("Komşu cihazlar", "display lldp neighbor brief"), ("Yönlendirme tablosu", "display ip routing-table"),
                ("Son kayıtlar", "display logbuffer"), ("İşlemci kullanımı", "display cpu-usage"), ("PoE durumu", "display poe power-state"), ("Donanım ve seri no", "display device"), ("Port yapılandırması", "display current-configuration interface {port}"),
            }),
            ("HPE / H3C Comware", new[]
            {
                ("Sürüm ve çalışma süresi", "display version"), ("Port durumu", "display interface brief"), ("IP arayüzleri", "display ip interface brief"), ("VLAN listesi", "display vlan brief"), ("MAC tablosu", "display mac-address"),
                ("MAC adresini bul", "display mac-address {mac}"), ("ARP tablosu", "display arp"), ("Komşu cihazlar", "display lldp neighbor-information list"), ("Yönlendirme tablosu", "display ip routing-table"),
                ("Son kayıtlar", "display logbuffer"), ("İşlemci kullanımı", "display cpu-usage"), ("PoE durumu", "display poe interface"), ("Donanım ve seri no", "display device manuinfo"), ("Port yapılandırması", "display current-configuration interface {port}"),
            }),
            ("FortiGate", new[]
            {
                ("Sürüm ve çalışma süresi", "get system status"), ("Port durumu", "get system interface physical"), ("ARP tablosu", "get system arp"), ("Yönlendirme tablosu", "get router info routing-table all"),
                ("İşlemci kullanımı", "get system performance status"), ("Küme (HA) durumu", "get system ha status"), ("VPN tünelleri", "get vpn ipsec tunnel summary"), ("Ping at", "execute ping {ip}"), ("Port yapılandırması", "show system interface {port}"),
            }),
            ("Linux", new[]
            {
                ("Sürüm ve çalışma süresi", "uname -a; uptime"), ("IP arayüzleri", "ip -br address"), ("Yönlendirme tablosu", "ip route"), ("Açık portlar", "ss -tulpn"), ("Disk kullanımı", "df -h"), ("Bellek kullanımı", "free -h"),
                ("Son kayıtlar", "journalctl -n 100 --no-pager"), ("Hizmet durumu", "systemctl status {service} --no-pager"),
            }),
        };

        /// <summary>Adds the commands of a vendor that are not there yet; returns how many.</summary>
        public static int Add(string vendor, List<Snippet> to)
        {
            int n = 0;
            foreach (var (name, text) in All.First(p => p.vendor == vendor).commands)
            {
                if (to.Any(s => s.Group == vendor && s.Text == text)) continue;
                to.Add(new Snippet { Group = vendor, Name = Tr(name), Text = text }); n++;
            }
            return n;
        }

        /// <summary>Adds snippets of a backup that are not here yet.</summary>
        public static void Merge(IEnumerable<Snippet> from, List<Snippet> to)
        { foreach (var s in from) if (!to.Any(x => x.Group == s.Group && x.Name == s.Name && x.Text == s.Text)) to.Add(s); }
    }
}
