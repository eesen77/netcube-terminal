using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NetcubeTerm.Net
{
    /// <summary>Asks GitHub for the newest release. Nothing about the user or the vault is sent; nothing is downloaded or installed.</summary>
    public static class Updates
    {
        public const string Page = "https://github.com/eesen77/netcube-terminal/releases/latest";
        private const string Api = "https://api.github.com/repos/eesen77/netcube-terminal/releases/latest";

        /// <summary>The newest version, or null when this one is current.</summary>
        public static async Task<string?> CheckAsync(string current)
        {
            var r = (HttpWebRequest)WebRequest.Create(Api);
            r.UserAgent = "NetcubeTerm"; r.Accept = "application/vnd.github+json"; r.Timeout = 15000;
            var work = Task.Run(() => { using var a = r.GetResponse(); using var s = new StreamReader(a.GetResponseStream()!); var b = new char[256 * 1024]; int n = s.ReadBlock(b, 0, b.Length); return new string(b, 0, n); });
            return Newer(await work.ConfigureAwait(false), current);
        }

        public static string? Newer(string json, string current)
        {
            var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?(\\d+(?:\\.\\d+){1,3})\"");
            if (!m.Success) throw new InvalidDataException(Tr("Sürüm bilgisi okunamadı."));
            return new Version(m.Groups[1].Value) > new Version(current) ? m.Groups[1].Value : null;
        }
    }
}
