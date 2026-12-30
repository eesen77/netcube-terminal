using System;
using System.Text;
using System.Text.RegularExpressions;

namespace NetcubeTerm.Core
{
    /// <summary>Decides whether and when a terminal connects again by itself.</summary>
    public sealed class Reconnect
    {
        private static readonly int[] Delays = { 3, 5, 10, 20, 30 };
        private const int Repeat = 60, Limit = 30 * 60; // seconds
        private static readonly Regex Leave = new(@"^\s*(exit|logout|quit|bye|logoff|lo)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Restart = new(@"\b(reload|reboot|restart|shutdown -r|system reset)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly Func<DateTime> _now;
        private readonly StringBuilder _line = new();
        private DateTime _left, _restarted;
        private int _tries, _waited;

        public Reconnect(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.UtcNow);

        /// <summary>A lost connection is being replaced.</summary>
        public bool Trying { get; private set; }

        /// <summary>Follows typed lines only to recognise leaving and restarting; nothing is kept.</summary>
        public void Typed(byte[] data)
        {
            foreach (char c in Encoding.UTF8.GetString(data))
            {
                if (c == 4) _left = _now(); // Ctrl+D
                else if (c == '\r')
                {
                    var l = _line.ToString(); _line.Clear();
                    if (Leave.IsMatch(l)) _left = _now(); else if (Restart.IsMatch(l)) _restarted = _now();
                }
                else if (c == '\b' || c == 127) { if (_line.Length > 0) _line.Length--; }
                else if (c < ' ') _line.Clear();
                else if (_line.Length < 80) _line.Append(c);
            }
        }

        /// <summary>After a working connection closed. A server that ends the session itself, for example for being idle, is left alone unless the user restarted it.</summary>
        public bool Wanted(bool lost) => _now() - _left > TimeSpan.FromSeconds(10) && (lost || _now() - _restarted < TimeSpan.FromMinutes(5));

        public void Connected() { Trying = false; _tries = _waited = 0; _line.Clear(); _restarted = default; }
        public void Stop() { Trying = false; _tries = _waited = 0; }

        /// <summary>Time until the next attempt; null after half an hour without success.</summary>
        public TimeSpan? Next()
        {
            if (_waited >= Limit) return null;
            int s = _tries < Delays.Length ? Delays[_tries] : Repeat;
            _tries++; _waited += s; Trying = true;
            return TimeSpan.FromSeconds(s);
        }
    }

    /// <summary>Blanks such as {port} or {vlan=10} in a saved command, filled in when it is sent.</summary>
    public static class SnippetFields
    {
        // Not ${shell} variables or {{templates}}.
        private static readonly Regex Field = new(@"(?<![${\\])\{([\p{L}_][\p{L}\p{N}_ -]{0,30})(?:=([^{}\r\n]*))?\}(?!\})", RegexOptions.CultureInvariant);

        public static System.Collections.Generic.List<(string name, string value)> Find(string text)
        {
            var r = new System.Collections.Generic.List<(string name, string value)>();
            foreach (Match m in Field.Matches(text))
            {
                int i = r.FindIndex(x => x.name == m.Groups[1].Value);
                if (i < 0) r.Add((m.Groups[1].Value, m.Groups[2].Value)); else if (r[i].value.Length == 0) r[i] = (r[i].name, m.Groups[2].Value);
            }
            return r;
        }

        public static string Fill(string text, Func<string, string> value) => Field.Replace(text, m => value(m.Groups[1].Value));

        public static bool IsSecret(string name) => Regex.IsMatch(name, "parola|şifre|sifre|password|secret|passwd", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
