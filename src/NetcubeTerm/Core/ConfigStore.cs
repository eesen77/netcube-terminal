using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NetcubeTerm.Core
{
    /// <summary>Encrypted device configurations: one log file per version that differs from the one before.</summary>
    public sealed class ConfigStore
    {
        private readonly Vault _vault; private readonly string _dir;
        private readonly object _lock = new();
        public ConfigStore(Vault vault, string dir) { _vault = vault; _dir = dir; }

        // The id finds the session after a rename; the address finds it after a restore on another computer.
        private static string Key(Session s) => s.Id + "|" + s.HostKeyId;

        /// <summary>All versions, newest first.</summary>
        public List<LogInfo> List() => SessionLogReader.List(_vault, _dir);

        public static List<LogInfo> Of(Session s, IEnumerable<LogInfo> all, Func<string, bool> sessionExists) =>
            all.Where(l => { var k = l.Endpoint.Split(new[] { '|' }, 2); return k[0] == s.Id || k.Length == 2 && k[1] == s.HostKeyId && !sessionExists(k[0]); }).ToList();

        public string Read(LogInfo i)
        {
            using var ms = new MemoryStream(); bool complete = false;
            foreach (var r in SessionLogReader.Read(_vault, i.Path))
                if (r.Type == LogRecordType.Output) ms.Write(r.Data, 0, r.Data.Length); else if (r.Type == LogRecordType.End) complete = true;
            if (!complete) throw new InvalidDataException(Tr("Bu yapılandırma dosyası eksik ya da değiştirilmiş."));
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>Stores the text unless it equals <paramref name="latest"/>. Returns whether a version was added.</summary>
        public bool Add(Session s, string text, LogInfo? latest)
        {
            if (latest != null)
                try { if (Same(Read(latest), text)) return false; }
                catch (Exception e) when (e is InvalidDataException || e is IOException) { } // unreadable: keep a new copy
            lock (_lock)
            {
                string? error = null;
                using (var w = new SessionLogWriter(_vault, _dir, s.DisplayName, Key(s))) { w.Failed += m => error = m; w.Output(Encoding.UTF8.GetBytes(text)); }
                if (error != null) throw new IOException(error);
            }
            return true;
        }

        private static readonly Regex Volatile = new(@"^\s*(! ?(Last configuration change|NVRAM config last updated|No configuration change since|Time:|Last configuration was)|ntp clock-period|Current configuration ?:|Building configuration|## Last (commit|changed)|# .*\bby RouterOS)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // FortiGate encrypts secrets anew every time it prints them.
        private static readonly Regex Secret = new(@"\bENC \S+");

        /// <summary>A line as it counts for comparing; null when it says nothing about the configuration.</summary>
        public static string? Significant(string line) => Volatile.IsMatch(line) ? null : Secret.Replace(line, "ENC *").TrimEnd();

        public static bool Same(string a, string b) => a.Split('\n').Select(Significant).Where(l => l != null).SequenceEqual(b.Split('\n').Select(Significant).Where(l => l != null));
    }

    public struct DiffLine { public char Kind; public string Text; }

    /// <summary>Line by line comparison (Myers).</summary>
    public static class TextDiff
    {
        private const int MaxEdits = 3000;

        /// <summary>Kind is ' ' for common, '-' for only in <paramref name="a"/>, '+' for only in <paramref name="b"/>.</summary>
        public static List<DiffLine> Compare(string[] a, string[] b)
        {
            // Volatile lines count as equal when both sides have one, whatever they say.
            static string K(string l) => ConfigStore.Significant(l) ?? "\u0001" + Regex.Replace(l.Trim(), @"[\W\d].*$", "");
            var ka = a.Select(K).ToArray(); var kb = b.Select(K).ToArray();
            int start = 0, ea = a.Length, eb = b.Length;
            while (start < ea && start < eb && ka[start] == kb[start]) start++;
            while (ea > start && eb > start && ka[ea - 1] == kb[eb - 1]) { ea--; eb--; }
            var r = new List<DiffLine>();
            void Add(char k, string t) => r.Add(new DiffLine { Kind = k, Text = t });
            for (int i = 0; i < start; i++) Add(' ', b[i]);
            Middle(ka, kb, start, ea, eb, (k, x, y) => Add(k, k == '-' ? a[x] : b[y]));
            for (int i = eb; i < b.Length; i++) Add(' ', b[i]);
            return r;
        }

        private static void Middle(string[] a, string[] b, int start, int ea, int eb, Action<char, int, int> add)
        {
            int n = ea - start, m = eb - start, max = Math.Min(n + m, MaxEdits), off = max + 1;
            var v = new int[2 * max + 3]; var trace = new List<int[]>(); int found = -1;
            for (int d = 0; d <= max && found < 0; d++)
            {
                // Only the diagonals this step can touch are kept.
                var copy = new int[2 * d + 3]; Array.Copy(v, off - d - 1 < 0 ? 0 : off - d - 1, copy, 0, Math.Min(copy.Length, v.Length - Math.Max(0, off - d - 1))); trace.Add(copy);
                for (int k = -d; k <= d; k += 2)
                {
                    int x = k == -d || k != d && v[off + k - 1] < v[off + k + 1] ? v[off + k + 1] : v[off + k - 1] + 1, y = x - k;
                    while (x < n && y < m && a[start + x] == b[start + y]) { x++; y++; }
                    v[off + k] = x;
                    if (x >= n && y >= m) { found = d; break; }
                }
            }
            if (found < 0) { for (int i = start; i < ea; i++) add('-', i, 0); for (int i = start; i < eb; i++) add('+', 0, i); return; }
            var steps = new List<(char, int, int)>(); int cx = n, cy = m;
            for (int d = found; d >= 0; d--)
            {
                var t = trace[d]; int At(int k) => t[k + d + 1];
                int k0 = cx - cy; int pk = k0 == -d || k0 != d && At(k0 - 1) < At(k0 + 1) ? k0 + 1 : k0 - 1, px = d == 0 ? 0 : At(pk), py = d == 0 ? 0 : px - pk;
                while (cx > px && cy > py) { cx--; cy--; steps.Add((' ', start + cx, start + cy)); }
                if (d > 0) { if (cx == px) steps.Add(('+', start + px, start + py)); else steps.Add(('-', start + px, start + py)); cx = px; cy = py; }
            }
            steps.Reverse();
            foreach (var (k, x, y) in steps) add(k, x, y);
        }

        /// <summary>Only changes with some lines around them; gaps become a single line of kind '@'.</summary>
        public static List<DiffLine> Shorten(List<DiffLine> all, int context = 3)
        {
            var keep = new bool[all.Count];
            for (int i = 0; i < all.Count; i++) if (all[i].Kind != ' ') for (int j = Math.Max(0, i - context); j <= Math.Min(all.Count - 1, i + context); j++) keep[j] = true;
            var r = new List<DiffLine>();
            for (int i = 0; i < all.Count; i++)
                if (keep[i]) r.Add(all[i]); else if (i == 0 || keep[i - 1]) r.Add(new DiffLine { Kind = '@', Text = "⋯" });
            return r;
        }
    }
}
