using System;
using System.Text.RegularExpressions;

namespace NetcubeTerm.Core
{
    public static class QuickConnect
    {
        private static readonly Regex Pattern = new(
            @"^(?:(?<proto>[a-z]+)(?:://|\s+))?(?:(?<user>[^@\s]+)@)?(?:\[(?<host>[0-9a-fA-F:.%]+)\]|(?<host>[^:\s\[\]/]+))(?::(?<port>\d{1,5}))?/?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Parses "[ssh|sftp|scp|telnet|rdp|vnc|raw://][user@]host[:port]"; SSH is the default.</summary>
        public static Session? Parse(string text)
        {
            if (Regex.IsMatch(text.Trim(), "^https?://", RegexOptions.IgnoreCase) && Uri.TryCreate(text.Trim(), UriKind.Absolute, out var url))
                return new Session { Protocol = Protocol.Browser, Host = url.AbsoluteUri, Port = 0 };
            var auto = Regex.Match(text.Trim(), @"^(?:serial|com)(?:[:@](\d{2,7}))?$", RegexOptions.IgnoreCase);
            if (auto.Success)
                return new Session { Protocol = Protocol.Serial, Port = 0, BaudRate = auto.Groups[1].Success ? int.Parse(auto.Groups[1].Value) : 9600 };
            var com = Regex.Match(text.Trim(), @"^(?:serial://)?(COM\d{1,3})(?:[:@](\d{2,7}))?$", RegexOptions.IgnoreCase);
            if (com.Success)
                return new Session { Protocol = Protocol.Serial, Port = 0, SerialPort = com.Groups[1].Value.ToUpperInvariant(), BaudRate = com.Groups[2].Success ? int.Parse(com.Groups[2].Value) : 9600 };
            var m = Pattern.Match(text.Trim());
            if (!m.Success) return null;
            var protocol = Protocol.Ssh;
            if (m.Groups["proto"].Success)
                switch (m.Groups["proto"].Value.ToLowerInvariant())
                {
                    case "ssh": break;
                    case "sftp": protocol = Protocol.Sftp; break;
                    case "telnet": protocol = Protocol.Telnet; break;
                    case "rdp": protocol = Protocol.Rdp; break;
                    case "vnc": protocol = Protocol.Vnc; break;
                    case "scp": protocol = Protocol.Scp; break;
                    case "raw": case "tcp": protocol = Protocol.Raw; break;
                    default: return null;
                }
            int port = Session.DefaultPort(protocol);
            if (m.Groups["port"].Success && (!int.TryParse(m.Groups["port"].Value, out port) || port < 1 || port > 65535)) return null;
            if (port == 0) return null; // raw TCP has no usual port
            var host = m.Groups["host"].Value;
            if (host.StartsWith("-", StringComparison.Ordinal)) return null;
            return new Session { Protocol = protocol, Host = host, Port = port, Username = m.Groups["user"].Value };
        }
    }
}
