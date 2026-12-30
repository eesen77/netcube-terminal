using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NetcubeTerm.Net
{
    /// <summary>Small FTP server for one user and one folder, IPv4. Plain FTP: only for trusted networks.</summary>
    public sealed class FtpServer : IDisposable
    {
        private const int MaxClients = 32;
        private readonly FileRoot _root; private readonly string _user, _password; private readonly bool _allowWrite; private readonly Action<string> _log;
        private readonly TcpListener _listener;
        private readonly HashSet<TcpClient> _clients = new();
        private volatile bool _stopped;

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public FtpServer(string root, IPAddress bind, int port, string user, string password, bool allowWrite, Action<string> log)
        {
            if (user.Length == 0 || password.Length == 0) throw new ArgumentException(Tr("FTP kullanıcı adı ve parolası boş olamaz."));
            _root = new FileRoot(root); _user = user; _password = password; _allowWrite = allowWrite; _log = log;
            _listener = new TcpListener(bind, port);
            _listener.Start();
            new Thread(Listen) { IsBackground = true, Name = "ftp" }.Start();
        }

        private void Listen()
        {
            while (!_stopped)
            {
                TcpClient c;
                try { c = _listener.AcceptTcpClient(); }
                catch (Exception) when (_stopped) { return; }
                catch (SocketException) { continue; }
                lock (_clients) { if (_stopped || _clients.Count >= MaxClients) { c.Close(); continue; } _clients.Add(c); }
                new Thread(() =>
                {
                    try { new Client(this, c).Run(); }
                    catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is InvalidOperationException) { }
                    finally { lock (_clients) _clients.Remove(c); c.Close(); }
                }) { IsBackground = true, Name = "ftp-client" }.Start();
            }
        }

        public void Dispose()
        {
            _stopped = true;
            _listener.Stop();
            lock (_clients) foreach (var c in _clients) c.Close();
        }

        private static bool SameText(string a, string b)
        {
            byte[] x = Encoding.UTF8.GetBytes(a), y = Encoding.UTF8.GetBytes(b);
            int diff = x.Length ^ y.Length;
            for (int i = 0; i < x.Length; i++) diff |= x[i] ^ y[i % y.Length];
            return diff == 0;
        }

        private sealed class Client
        {
            private static readonly Encoding Utf8 = new UTF8Encoding(false);
            private readonly FtpServer _o; private readonly TcpClient _tcp; private readonly NetworkStream _net;
            private readonly IPAddress _remote;
            private string _cwd = "/", _name = ""; private string? _renameFrom; private long _restart; private int _failures; private bool _in;
            private TcpListener? _passive; private IPEndPoint? _active;

            public Client(FtpServer o, TcpClient tcp)
            { _o = o; _tcp = tcp; _net = tcp.GetStream(); _net.ReadTimeout = 5 * 60 * 1000; _net.WriteTimeout = 30000; _remote = ((IPEndPoint)tcp.Client.RemoteEndPoint).Address; }

            private void Log(string m) => _o._log($"FTP {_remote}: {m}");
            private void Reply(string line) { var b = Utf8.GetBytes(line + "\r\n"); _net.Write(b, 0, b.Length); }

            private string? ReadLine()
            {
                var line = new MemoryStream();
                for (; ; )
                {
                    int b = _net.ReadByte();
                    if (b < 0 || line.Length > 4096) return null;
                    if (b == '\n') return Utf8.GetString(line.ToArray()).TrimEnd('\r');
                    line.WriteByte((byte)b);
                }
            }

            public void Run()
            {
                Log(Tr("bağlandı"));
                try
                {
                    Reply("220 NetcubeTerm FTP");
                    while (ReadLine() is { } line)
                    {
                        int sp = line.IndexOf(' ');
                        var cmd = (sp < 0 ? line : line.Substring(0, sp)).ToUpperInvariant(); var arg = sp < 0 ? "" : line.Substring(sp + 1);
                        if (cmd == "QUIT") { Reply("221 Bye"); return; }
                        try { if (!Execute(cmd, arg)) return; }
                        catch (Exception e) when (e is UnauthorizedAccessException || e is IOException && e.InnerException is not SocketException) { Reply("550 Failed"); Log(Tr("hata – ") + e.Message); }
                    }
                }
                finally { _passive?.Stop(); Log(Tr("ayrıldı")); }
            }

            private bool Execute(string cmd, string arg)
            {
                switch (cmd)
                {
                    case "USER": _name = arg; _in = false; Reply("331 Password required"); return true;
                    case "PASS":
                        if (SameText(_name, _o._user) & SameText(arg, _o._password)) { _in = true; Reply("230 Logged in"); Log(Tr("oturum açtı")); return true; }
                        Log(Tr("hatalı parola"));
                        Thread.Sleep(1500);
                        Reply("530 Login incorrect");
                        return ++_failures < 3;
                    case "FEAT": Reply("211-Features\r\n UTF8\r\n SIZE\r\n MDTM\r\n EPSV\r\n REST STREAM\r\n211 End"); return true;
                    case "SYST": Reply("215 UNIX Type: L8"); return true;
                    case "NOOP": Reply("200 OK"); return true;
                    case "OPTS": Reply(arg.ToUpperInvariant().StartsWith("UTF8") ? "200 OK" : "501 Unknown option"); return true;
                    case "AUTH": Reply("502 TLS not supported"); return true;
                }
                if (!_in) { Reply("530 Please log in"); return true; }
                switch (cmd)
                {
                    case "PWD": case "XPWD": Reply($"257 \"{_cwd.Replace("\"", "\"\"")}\""); break;
                    case "CWD": case "XCWD": case "CDUP":
                        var to = cmd == "CDUP" ? ".." : arg;
                        if (_o._root.Resolve(_cwd, to) is { } d && Directory.Exists(d)) { _cwd = FileRoot.Normalize(_cwd, to); Reply("250 OK"); } else Reply("550 No such directory");
                        break;
                    case "TYPE": case "MODE": case "STRU": Reply("200 OK"); break;
                    case "ALLO": Reply("202 OK"); break;
                    case "REST": Reply(long.TryParse(arg, out _restart) && _restart >= 0 ? "350 OK" : "501 Bad offset"); return true;
                    case "PASV": case "EPSV": Passive(cmd == "EPSV"); break;
                    case "PORT": Port(arg.Split(',')); break;
                    case "EPRT": var e = arg.Split('|'); if (e.Length == 5 && e[1] == "1" && int.TryParse(e[3], out var ep)) SetActive(e[2], ep); else Reply("522 Use IPv4"); break;
                    case "LIST": case "NLST": List(arg, cmd == "LIST"); break;
                    case "SIZE": case "MDTM":
                        if (_o._root.Resolve(_cwd, arg) is { } p && File.Exists(p)) Reply("213 " + (cmd == "SIZE" ? new FileInfo(p).Length.ToString() : File.GetLastWriteTimeUtc(p).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)));
                        else Reply("550 No such file");
                        break;
                    case "RETR": Retrieve(arg); break;
                    case "STOR": case "DELE": case "MKD": case "XMKD": case "RMD": case "XRMD": case "RNFR": case "RNTO": Modify(cmd, arg); break;
                    default: Reply("502 Not implemented"); break;
                }
                _restart = 0;
                return true;
            }

            private void Modify(string cmd, string arg)
            {
                var path = _o._root.Resolve(_cwd, arg);
                bool isRoot = FileRoot.Normalize(_cwd, arg) == "/";
                if (!_o._allowWrite || path == null || isRoot) { Reply("550 Permission denied"); Log(TrF($"reddedildi – {cmd} {arg}")); return; }
                switch (cmd)
                {
                    case "STOR":
                        if (_restart > 0) { Reply("504 Resume not supported for uploads"); return; }
                        long size = 0;
                        Transfer(s => FileRoot.Receive(path, f => { s.CopyTo(f); size = f.Length; }), () => Log(TrF($"alındı – {arg} ({Core.LogInfo.FormatSize(size)})")));
                        return;
                    case "DELE": if (!File.Exists(path)) { Reply("550 No such file"); return; } File.Delete(path); break;
                    case "MKD": case "XMKD": Directory.CreateDirectory(path); Reply($"257 \"{FileRoot.Normalize(_cwd, arg).Replace("\"", "\"\"")}\" created"); Log(Tr("klasör oluşturuldu – ") + arg); return;
                    case "RMD": case "XRMD": if (!Directory.Exists(path)) { Reply("550 No such directory"); return; } Directory.Delete(path, false); break;
                    case "RNFR": if (!File.Exists(path) && !Directory.Exists(path)) { Reply("550 Not found"); return; } _renameFrom = path; Reply("350 Ready"); return;
                    case "RNTO":
                        if (_renameFrom == null) { Reply("503 RNFR first"); return; }
                        Directory.Move(_renameFrom, path); _renameFrom = null; break; // moves files as well
                }
                Reply("250 OK"); Log($"{cmd} {arg}");
            }

            private void Retrieve(string arg)
            {
                if (_o._root.Resolve(_cwd, arg) is not { } path || !File.Exists(path)) { Reply("550 No such file"); return; }
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                f.Position = Math.Min(_restart, f.Length);
                Transfer(s => f.CopyTo(s, 128 * 1024), () => Log(TrF($"gönderildi – {arg} ({Core.LogInfo.FormatSize(f.Length)})")));
            }

            private void List(string arg, bool details)
            {
                // Some clients send ls switches such as "-la".
                if (arg.StartsWith("-")) { int i = arg.IndexOf(' '); arg = i < 0 ? "" : arg.Substring(i + 1); }
                if (_o._root.Resolve(_cwd, arg) is not { } path || !Directory.Exists(path)) { Reply("550 No such directory"); return; }
                var sb = new StringBuilder();
                foreach (var i in new DirectoryInfo(path).EnumerateFileSystemInfos())
                {
                    if (!details) { sb.Append(i.Name).Append("\r\n"); continue; }
                    bool dir = i is DirectoryInfo;
                    var t = i.LastWriteTime;
                    var date = t.ToString(Math.Abs((DateTime.Now - t).TotalDays) < 180 ? "MMM dd HH:mm" : "MMM dd  yyyy", CultureInfo.InvariantCulture);
                    sb.Append($"{(dir ? "drwxr-xr-x" : "-rw-r--r--")} 1 ftp ftp {(dir ? 0 : ((FileInfo)i).Length),12} {date} {i.Name}\r\n");
                }
                var b = Utf8.GetBytes(sb.ToString());
                Transfer(s => s.Write(b, 0, b.Length), null);
            }

            private void Passive(bool extended)
            {
                _passive?.Stop(); _active = null;
                var ip = ((IPEndPoint)_tcp.Client.LocalEndPoint).Address;
                _passive = new TcpListener(ip, 0); _passive.Start(1);
                int p = ((IPEndPoint)_passive.LocalEndpoint).Port;
                Reply(extended ? $"229 Entering Extended Passive Mode (|||{p}|)" : $"227 Entering Passive Mode ({ip.ToString().Replace('.', ',')},{p >> 8},{p & 255})");
            }

            private void Port(string[] a)
            {
                if (a.Length == 6 && int.TryParse(a[4], out var hi) && int.TryParse(a[5], out var lo)) SetActive(string.Join(".", a, 0, 4), hi << 8 | lo);
                else Reply("501 Bad address");
            }

            private void SetActive(string host, int port)
            {
                // Only back to the client itself, or the server could be used to reach other machines.
                if (!IPAddress.TryParse(host, out var ip) || !ip.Equals(_remote) || port < 1024 || port > 65535) { Reply("501 Address refused"); return; }
                _passive?.Stop(); _passive = null; _active = new IPEndPoint(ip, port);
                Reply("200 OK");
            }

            private void Transfer(Action<NetworkStream> work, Action? done)
            {
                if (_passive == null && _active == null) { Reply("425 Use PASV or PORT first"); return; }
                Reply("150 Opening data connection");
                TcpClient? data = null;
                try
                {
                    if (_active != null) { data = new TcpClient(); if (!data.ConnectAsync(_active.Address, _active.Port).Wait(10000)) throw new IOException(Tr("Veri bağlantısı kurulamadı.")); }
                    else
                    {
                        var limit = DateTime.UtcNow.AddSeconds(15);
                        while (data == null)
                        {
                            while (!_passive!.Pending()) { if (_o._stopped || DateTime.UtcNow > limit) throw new IOException(Tr("Veri bağlantısı gelmedi.")); Thread.Sleep(10); }
                            var c = _passive.AcceptTcpClient();
                            if (((IPEndPoint)c.Client.RemoteEndPoint).Address.Equals(_remote)) data = c; else c.Close();
                        }
                    }
                    using (var s = data.GetStream()) { s.ReadTimeout = s.WriteTimeout = 60000; work(s); }
                    done?.Invoke();
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is AggregateException || e is UnauthorizedAccessException)
                { Reply("426 Transfer failed"); Log(Tr("aktarım başarısız – ") + (e.InnerException ?? e).Message); return; }
                finally { data?.Close(); _passive?.Stop(); _passive = null; _active = null; }
                Reply("226 Transfer complete");
            }
        }
    }
}
