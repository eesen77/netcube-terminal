using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NetcubeTerm.Core;

namespace NetcubeTerm.Net
{
    public enum Health { Unknown, Up, Warning, Down }

    public static class NetTools
    {
        public const int MaxHosts = 4096;

        public static uint ToUInt(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        public static IPAddress ToIp(uint v) => new(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });

        /// <summary>Accepts "10.0.0.0/24", "10.0.0.5-10.0.0.9", "10.0.0.5-9" or a single address.</summary>
        public static List<IPAddress> ParseRange(string text)
        {
            text = text.Trim();
            uint from, to;
            if (text.Contains("/"))
            {
                var p = text.Split('/');
                uint ip = V4(p[0]);
                if (p.Length != 2 || !int.TryParse(p[1], out var bits) || bits < 0 || bits > 32) throw new FormatException(Tr("Ağ maskesi geçersiz."));
                uint mask = bits == 0 ? 0 : uint.MaxValue << (32 - bits);
                from = ip & mask; to = from | ~mask;
                if (bits < 31) { from++; to--; }
            }
            else if (text.Contains("-"))
            {
                var p = text.Split('-');
                from = V4(p[0]);
                to = p[1].Contains(".") ? V4(p[1]) : byte.TryParse(p[1].Trim(), out var last) ? (from & 0xFFFFFF00) | last : throw new FormatException(Tr("Adres aralığı geçersiz."));
            }
            else from = to = V4(text);
            if (to < from) throw new FormatException(Tr("Aralığın sonu başından küçük."));
            if (to - from >= MaxHosts) throw new FormatException(TrF($"Aralık çok büyük; en fazla {MaxHosts} adres taranabilir (/20)."));
            var list = new List<IPAddress>();
            for (uint i = 0; i <= to - from; i++) list.Add(ToIp(from + i));
            return list;
        }

        private static uint V4(string s) =>
            s.Trim().Split('.').Length == 4 && IPAddress.TryParse(s.Trim(), out var a) && a.AddressFamily == AddressFamily.InterNetwork ? ToUInt(a) : throw new FormatException(TrF($"\"{s.Trim()}\" geçerli bir IPv4 adresi değil."));

        /// <summary>Accepts "22,80,8000-8100".</summary>
        public static List<int> ParsePorts(string text)
        {
            var set = new SortedSet<int>();
            foreach (var part in text.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Split('-');
                int b = 0;
                if (p.Length > 2 || !int.TryParse(p[0], out var a) || p.Length == 2 && !int.TryParse(p[1], out b)) throw new FormatException(TrF($"\"{part}\" geçerli bir port değil."));
                if (p.Length == 1) b = a;
                if (a < 1 || b > 65535 || b < a) throw new FormatException(TrF($"\"{part}\" geçerli bir port aralığı değil."));
                for (int i = a; i <= b; i++) set.Add(i);
            }
            if (set.Count == 0) throw new FormatException(Tr("En az bir port girin."));
            return set.ToList();
        }

        /// <summary>Connection time in ms, or null when the port did not accept within the timeout.</summary>
        public static async Task<long?> TcpProbe(string host, int port, int timeoutMs)
        {
            var client = new TcpClient(AddressFamily.InterNetworkV6);
            client.Client.DualMode = true;
            var sw = Stopwatch.StartNew();
            try
            {
                var connect = client.ConnectAsync(host, port);
                _ = connect.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                if (await Task.WhenAny(connect, Task.Delay(timeoutMs)).ConfigureAwait(false) != connect) return null;
                await connect.ConfigureAwait(false);
                return sw.ElapsedMilliseconds;
            }
            catch (Exception) { return null; }
            finally { client.Close(); }
        }

        public static async Task<long?> PingHost(string host, int timeoutMs)
        {
            using var p = new Ping();
            try { var r = await p.SendPingAsync(host, timeoutMs).ConfigureAwait(false); return r.Status == IPStatus.Success ? r.RoundtripTime : (long?)null; }
            catch (Exception) { return null; }
        }

        /// <summary>Green: service answers. Yellow: slow, or the host is up but the service is not. Red: nothing answers.</summary>
        public static async Task<Health> Check(Session s)
        {
            string host = s.Host; int port = s.Port;
            // Behind a jump host only the jump host can tell.
            if (s.Protocol == Protocol.Shell || s.JumpId.Length > 0) return Health.Unknown;
            if (s.Protocol == Protocol.Serial && s.SerialPort == Session.AutoPort) return Connections.SerialConnection.Candidates(Connections.SerialConnection.Ports()).Count > 0 ? Health.Up : Health.Down;
            if (s.Protocol == Protocol.Serial) return System.IO.Ports.SerialPort.GetPortNames().Contains(s.SerialPort, StringComparer.OrdinalIgnoreCase) ? Health.Up : Health.Down;
            if (s.Protocol == Protocol.Browser) { if (!Uri.TryCreate(s.Host, UriKind.Absolute, out var u)) return Health.Unknown; host = u.DnsSafeHost; port = u.Port; }
            var ms = await TcpProbe(host, port, 3000).ConfigureAwait(false);
            if (ms != null) return ms > 500 ? Health.Warning : Health.Up;
            return await PingHost(host, 1500).ConfigureAwait(false) != null ? Health.Warning : Health.Down;
        }

        /// <summary>Runs jobs with limited parallelism, stopping early when cancelled.</summary>
        public static async Task ForEach<T>(IEnumerable<T> items, int parallel, CancellationToken ct, Func<T, Task> action)
        {
            using var e = items.GetEnumerator();
            var gate = new object();
            await Task.WhenAll(Enumerable.Range(0, parallel).Select(_ => Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    T item;
                    lock (gate) { if (!e.MoveNext()) return; item = e.Current; }
                    await action(item).ConfigureAwait(false);
                }
            }))).ConfigureAwait(false);
        }

        [DllImport("iphlpapi")] private static extern int SendARP(uint dest, uint src, byte[] mac, ref int len);
        /// <summary>MAC address of a host on the local network, empty otherwise.</summary>
        public static string Mac(IPAddress ip)
        {
            var mac = new byte[6]; int len = 6;
            return SendARP(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), 0, mac, ref len) == 0 && len == 6 ? BitConverter.ToString(mac).Replace('-', ':') : "";
        }

        public static IEnumerable<(IPAddress ip, int prefix, string name)> LocalAddresses() =>
            from n in NetworkInterface.GetAllNetworkInterfaces()
            where n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
            let props = n.GetIPProperties()
            orderby props.GatewayAddresses.Count == 0
            from a in props.UnicastAddresses
            where a.Address.AddressFamily == AddressFamily.InterNetwork
            select (a.Address, a.PrefixLength, n.Name);

        public sealed class PortRow
        {
            public string Protocol { get; set; } = ""; public string Local { get; set; } = ""; public int Port { get; set; }
            public string Remote { get; set; } = ""; public string State { get; set; } = ""; public int Pid { get; set; } public string Process { get; set; } = "";
        }

        [DllImport("iphlpapi")] private static extern int GetExtendedTcpTable(IntPtr t, ref int size, bool order, int af, int cls, int r);
        [DllImport("iphlpapi")] private static extern int GetExtendedUdpTable(IntPtr t, ref int size, bool order, int af, int cls, int r);

        /// <summary>TCP connections and listeners plus bound UDP ports, with the owning process.</summary>
        public static List<PortRow> OpenPorts()
        {
            var rows = new List<PortRow>();
            string[] states = { "", Tr("Kapalı"), Tr("Dinliyor"), Tr("SYN gönderildi"), Tr("SYN alındı"), Tr("Bağlı"), Tr("FIN bekleme 1"), Tr("FIN bekleme 2"), Tr("Kapatma bekleniyor"), Tr("Kapanıyor"), Tr("Son ACK"), Tr("Zaman bekleme"), Tr("Silme") };
            var names = new Dictionary<int, string>();
            foreach (var p in Process.GetProcesses()) using (p) names[p.Id] = p.ProcessName;
            foreach (bool tcp in new[] { true, false })
                foreach (int af in new[] { 2, 23 })
                {
                    int size = 0;
                    int Get(IntPtr buf) => tcp ? GetExtendedTcpTable(buf, ref size, false, af, 5, 0) : GetExtendedUdpTable(buf, ref size, false, af, 1, 0);
                    Get(IntPtr.Zero);
                    var mem = IntPtr.Zero;
                    try
                    {
                        int rc = 122;
                        // The table can grow between the two calls.
                        for (int i = 0; i < 5 && rc == 122; i++) { Marshal.FreeHGlobal(mem); size += 4096; mem = Marshal.AllocHGlobal(size); rc = Get(mem); }
                        if (rc != 0) continue;
                        int Int(int o) => Marshal.ReadInt32(mem, o);
                        IPAddress Addr(int o) { var b = new byte[af == 2 ? 4 : 16]; Marshal.Copy(mem + o, b, 0, b.Length); return new IPAddress(b); }
                        int Port(int o) => Marshal.ReadByte(mem, o) << 8 | Marshal.ReadByte(mem, o + 1);
                        int stride = tcp ? (af == 2 ? 24 : 56) : (af == 2 ? 12 : 28), count = Int(0);
                        for (int i = 0, o = 4; i < count; i++, o += stride)
                        {
                            var r = new PortRow { Protocol = (tcp ? "TCP" : "UDP") + (af == 23 ? "v6" : "") };
                            if (tcp && af == 2) { r.State = states[Math.Min(Int(o), 12)]; r.Local = Addr(o + 4).ToString(); r.Port = Port(o + 8); r.Remote = Int(o) == 2 ? "" : $"{Addr(o + 12)}:{Port(o + 16)}"; r.Pid = Int(o + 20); }
                            else if (tcp) { r.Local = Addr(o).ToString(); r.Port = Port(o + 20); r.State = states[Math.Min(Int(o + 48), 12)]; r.Remote = Int(o + 48) == 2 ? "" : $"[{Addr(o + 24)}]:{Port(o + 44)}"; r.Pid = Int(o + 52); }
                            else if (af == 2) { r.Local = Addr(o).ToString(); r.Port = Port(o + 4); r.Pid = Int(o + 8); }
                            else { r.Local = Addr(o).ToString(); r.Port = Port(o + 20); r.Pid = Int(o + 24); }
                            r.Process = names.TryGetValue(r.Pid, out var n) ? n : "";
                            rows.Add(r);
                        }
                    }
                    finally { Marshal.FreeHGlobal(mem); }
                }
            return rows.OrderBy(r => r.State != Tr("Dinliyor")).ThenBy(r => r.Port).ToList();
        }

        public static string ServiceName(int port) => port switch
        {
            20 => Tr("FTP veri"), 21 => "FTP", 22 => "SSH", 23 => "Telnet", 25 => "SMTP", 53 => "DNS", 80 => "HTTP", 88 => "Kerberos", 110 => "POP3", 135 => "RPC", 139 => "NetBIOS", 143 => "IMAP", 161 => "SNMP", 389 => "LDAP",
            443 => "HTTPS", 445 => "SMB", 465 => "SMTPS", 514 => "Syslog", 587 => "SMTP", 636 => "LDAPS", 993 => "IMAPS", 995 => "POP3S", 1433 => "SQL Server", 1521 => "Oracle", 1723 => "PPTP", 3128 => "Proxy", 3306 => "MySQL",
            3389 => "RDP", 5060 => "SIP", 5432 => "PostgreSQL", 5900 => "VNC", 5985 => "WinRM", 6379 => "Redis", 8080 => "HTTP", 8291 => "Winbox", 8443 => "HTTPS", 9100 => Tr("Yazıcı"), 10443 => "HTTPS", 27017 => "MongoDB", _ => ""
        };
        public const string CommonPorts = "21,22,23,25,53,80,88,110,135,139,143,161,389,443,445,465,514,587,636,993,995,1433,1521,1723,3128,3306,3389,5060,5432,5900,5985,6379,8080,8291,8443,9100,10443,27017";
    }
}
