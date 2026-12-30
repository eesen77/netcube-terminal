using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace NetcubeTerm.Connections
{
    /// <summary>Answers the user name and password questions of a Telnet server, once each.</summary>
    public sealed class TelnetLogin
    {
        private static readonly Regex UserPrompt = new(@"(user ?name|login|user|kullanıcı adı)\s*:\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex PasswordPrompt = new(@"(password|passcode|parola|şifre)[^\r\n]{0,30}:\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly string _user, _password;
        private readonly DateTime _until = DateTime.UtcNow.AddSeconds(60);
        private bool _userSent, _passwordSent;
        private string _tail = "";

        public TelnetLogin(string user, string password) { _user = user; _password = password; }

        /// <summary>The server asked again after both answers were given.</summary>
        public bool Refused { get; private set; }
        /// <summary>At least one answer was sent.</summary>
        public bool Answered => _userSent || _passwordSent;
        public bool Done => _passwordSent || DateTime.UtcNow > _until;

        public static bool AsksPassword(string text) => PasswordPrompt.IsMatch(text);

        /// <summary>Takes output of the server; returns what to type, or null.</summary>
        public byte[]? Feed(string output)
        {
            _tail += output; if (_tail.Length > 400) _tail = _tail.Substring(_tail.Length - 400);
            bool user = UserPrompt.IsMatch(_tail), pass = !user && PasswordPrompt.IsMatch(_tail);
            if (!user && !pass) return null;
            if (_passwordSent) { Refused = true; return null; }
            if (DateTime.UtcNow > _until) return null;
            if (user && !_userSent && _user.Length > 0) { _userSent = true; _tail = ""; return Encoding.UTF8.GetBytes(_user + "\r"); }
            if (pass && _password.Length > 0) { _passwordSent = true; _tail = ""; return Encoding.UTF8.GetBytes(_password + "\r"); }
            return null;
        }
    }

    /// <summary>How one kind of device prints its configuration. All commands only read.</summary>
    public sealed class DeviceProfile
    {
        public string Id = "", Name = "", Command = "";
        public string[] Setup = new string[0];
        /// <summary>Has an unprivileged mode with a "&gt;" prompt that must be left with "enable".</summary>
        public bool Enable;

        public static readonly DeviceProfile[] All =
        {
            new() { Id = "cisco", Name = "Cisco IOS / IOS-XE / NX-OS", Setup = new[] { "terminal length 0" }, Command = "show running-config", Enable = true },
            new() { Id = "aruba", Name = "Aruba CX / ArubaOS-Switch", Setup = new[] { "no page" }, Command = "show running-config", Enable = true },
            new() { Id = "huawei", Name = "Huawei VRP", Setup = new[] { "screen-length 0 temporary" }, Command = "display current-configuration" },
            new() { Id = "comware", Name = "HPE / H3C Comware", Setup = new[] { "screen-length disable" }, Command = "display current-configuration" },
            new() { Id = "fortigate", Name = "FortiGate", Command = "show" },
            new() { Id = "juniper", Name = "Juniper Junos", Setup = new[] { "set cli screen-length 0" }, Command = "show configuration" },
            new() { Id = "mikrotik", Name = "MikroTik RouterOS", Command = "/export" },
        };

        public const string Custom = "custom";

        /// <summary>Null when the kind is unknown. Custom commands are separated by ";" and the last one prints the configuration.</summary>
        public static DeviceProfile? Find(string id, string commands)
        {
            if (id != Custom) return All.FirstOrDefault(p => p.Id == id);
            var c = commands.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            return c.Length == 0 ? null : new DeviceProfile { Id = Custom, Name = commands, Setup = c.Take(c.Length - 1).ToArray(), Command = c[c.Length - 1] };
        }
    }

    public sealed class DeviceLoginException : Exception { public DeviceLoginException(string m) : base(m) { } }

    /// <summary>Drives the command line of a device over a terminal connection and returns its configuration.</summary>
    public sealed class ConfigReader
    {
        private static readonly Regex Prompt = new(@"^[^\r\n]{1,120}[>#\]\$%]\s*$");
        private static readonly Regex Pager = new(@"(-+\s*\(?more\)?\b[^\r\n]{0,60}|<-+\s*more\s*-+>|---\(more[^\r\n]{0,20}|press any key[^\r\n]{0,60}|lines \d+-\d+[^\r\n]{0,20})\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Refusal = new(@"^\s*(%\s*\S.*|\^|.*(invalid input|unrecognized command|unknown command|unknown action|bad command name|syntax error|command parse error|permission denied|not authorized|authorization failed).*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly ITerminalConnection _c; private readonly DeviceProfile _p; private readonly string _enable; private readonly TelnetLogin? _login; private readonly CancellationToken _stop;
        private readonly object _lock = new();
        private readonly StringBuilder _text = new();
        private readonly Decoder _utf8 = Encoding.UTF8.GetDecoder();
        private DateTime _last = DateTime.UtcNow;
        private string? _closed;

        /// <summary>Longest silence before giving up. Large switches think for a while before they print.</summary>
        public TimeSpan Patience = TimeSpan.FromSeconds(60);
        public TimeSpan Quiet = TimeSpan.FromMilliseconds(600);

        public ConfigReader(ITerminalConnection c, DeviceProfile p, string enable, TelnetLogin? login, CancellationToken stop) { _c = c; _p = p; _enable = enable; _login = login; _stop = stop; }

        /// <summary>Blocks; call it on a background thread. The caller disposes the connection.</summary>
        public string Read()
        {
            _c.Data += d =>
            {
                lock (_lock) { var ch = new char[d.Length + 2]; int n = _utf8.GetChars(d, 0, d.Length, ch, 0); _text.Append(ch, 0, n); _last = DateTime.UtcNow; Monitor.PulseAll(_lock); }
            };
            _c.Closed += r => { lock (_lock) { _closed = r; Monitor.PulseAll(_lock); } };
            _c.Connect(250, 200);
            var prompt = WaitFirstPrompt();
            if (_p.Enable && prompt.EndsWith(">")) prompt = Elevate();
            foreach (var s in _p.Setup) Run(s, prompt);
            var lines = Run(_p.Command, prompt);
            // A refused command prints a line or two; a real configuration is longer.
            if (lines.Count < 12 && lines.FirstOrDefault(l => Refusal.IsMatch(l) && l.Trim() != "^") is { } bad) throw new InvalidDataException(TrF($"Cihaz komutu kabul etmedi: {bad.Trim()}"));
            if (lines.Count(l => l.Trim().Length > 0) < 3) throw new InvalidDataException(Tr("Cihaz yapılandırma göndermedi. Cihaz türünü denetleyin."));
            try { _c.Send(Encoding.ASCII.GetBytes("exit\r")); } catch (Exception) { }
            return string.Join("\n", lines) + "\n";
        }

        private string LastLine() { var t = Render(_text.ToString(Math.Max(0, _text.Length - 2000), Math.Min(2000, _text.Length))); return t[t.Count - 1]; }

        /// <summary>Waits until the output has been quiet and <paramref name="ready"/> accepts its last line.</summary>
        private string Wait(Func<string, bool> ready, Action? onSilence = null)
        {
            var start = DateTime.UtcNow; bool nudged = false;
            lock (_lock)
                for (; ; )
                {
                    _stop.ThrowIfCancellationRequested();
                    var idle = DateTime.UtcNow - (_last > start ? _last : start);
                    if (_text.Length > 64 * 1024 * 1024) throw new InvalidDataException(Tr("Cihaz çok fazla veri gönderdi."));
                    if (idle >= Quiet)
                    {
                        var line = LastLine();
                        if (Pager.IsMatch(line)) { _text.Append('\r').Append(' ', line.Length).Append('\r'); start = _last = DateTime.UtcNow; Send(" "); continue; }
                        if (ready(line)) return line.Trim();
                        if (!nudged && onSilence != null && idle > TimeSpan.FromSeconds(3)) { nudged = true; onSilence(); }
                    }
                    if (_closed != null) throw new IOException(_closed);
                    if (idle > Patience) throw new TimeoutException(Tr("Cihaz beklenen yanıtı vermedi (zaman aşımı)."));
                    Monitor.Wait(_lock, 100);
                }
        }

        private void Send(string s) => _c.Send(Encoding.UTF8.GetBytes(s));

        private string WaitFirstPrompt()
        {
            int seen = 0;
            return Wait(line =>
            {
                if (_login != null)
                {
                    var answer = _login.Feed(_text.ToString(seen, _text.Length - seen)); seen = _text.Length;
                    if (_login.Refused) throw new DeviceLoginException(Tr("Giriş reddedildi."));
                    if (answer != null) { _c.Send(answer); _last = DateTime.UtcNow; return false; }
                }
                return Prompt.IsMatch(line);
            }, () => { if (_login == null || !_login.Answered) Send("\r"); }); // a server still checking the password must not get more input
        }

        private string Elevate()
        {
            Send("enable\r");
            var line = Wait(l => l.TrimEnd().EndsWith("#") || TelnetLogin.AsksPassword(l) || l.TrimEnd().EndsWith(">") && !l.Contains("enable"));
            if (TelnetLogin.AsksPassword(line))
            {
                if (_enable.Length == 0) throw new DeviceLoginException(Tr("Cihaz enable parolası istiyor; oturuma ya da klasöre ekleyin."));
                Send(_enable + "\r");
                line = Wait(l => l.TrimEnd().EndsWith("#") || TelnetLogin.AsksPassword(l) || l.TrimEnd().EndsWith(">"));
            }
            return line.EndsWith("#") ? line : throw new DeviceLoginException(Tr("Cihaz enable parolasını kabul etmedi."));
        }

        private List<string> Run(string command, string prompt)
        {
            lock (_lock) _text.Clear();
            Send(command + "\r");
            Wait(l => l.Trim() == prompt);
            List<string> lines;
            lock (_lock) lines = Render(_text.ToString());
            lines.RemoveAt(lines.Count - 1);
            int echo = lines.FindIndex(l => l.Contains(command));
            if (echo >= 0 && echo < 3) lines.RemoveRange(0, echo + 1);
            while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
            while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
            return lines;
        }

        /// <summary>What a terminal would show: pagers erase themselves with CR, backspace or escape codes. Never empty.</summary>
        public static List<string> Render(string text)
        {
            var lines = new List<string>(); var line = new StringBuilder(); int col = 0;
            void Put(char c) { if (col < line.Length) line[col] = c; else line.Append(c); col++; }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n') { lines.Add(line.ToString().TrimEnd()); line.Clear(); col = 0; }
                else if (c == '\r') col = 0;
                else if (c == '\b') { if (col > 0) col--; }
                else if (c == '\t') Put(c);
                else if (c == 27 && i + 1 < text.Length)
                {
                    char k = text[++i];
                    if (k == '[')
                    {
                        int j = i + 1; while (j < text.Length && (text[j] < '@' || text[j] > '~')) j++;
                        if (j >= text.Length) break;
                        int.TryParse(text.Substring(i + 1, j - i - 1), out var n);
                        if (text[j] == 'D') col = Math.Max(0, col - Math.Max(1, n));
                        else if (text[j] == 'G') col = Math.Min(line.Length, Math.Max(0, n - 1));
                        else if (text[j] == 'K') { if (n == 2) { for (int x = 0; x < line.Length; x++) line[x] = ' '; } else if (n == 0 && col < line.Length) line.Length = col; }
                        i = j;
                    }
                    else if (k == ']') { while (i < text.Length && text[i] != 7 && !(text[i] == '\\' && text[i - 1] == 27)) i++; }
                    else if (k == '(' || k == ')') i++;
                }
                else if (c >= ' ' && c != 127) Put(c);
            }
            lines.Add(line.ToString().TrimEnd());
            return lines;
        }
    }
}
