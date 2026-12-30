using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace NetcubeTerm.Core
{
    public sealed class ImportResult
    {
        public Folder Root { get; } = new();
        public int Imported;
        /// <summary>Sessions of a kind this program does not have, as "name (kind)".</summary>
        public List<string> Skipped { get; } = new();
        public List<string> Notes { get; } = new();

        internal Folder FolderAt(string path)
        {
            var f = Root;
            foreach (var part in path.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var next = f.Folders.FirstOrDefault(x => x.Name == part);
                if (next == null) f.Folders.Add(next = new Folder { Name = part });
                f = next;
            }
            return f;
        }

        internal static int Port(string? text, Protocol p) => int.TryParse(text, out var n) && n > 0 && n < 65536 ? n : Session.DefaultPort(p);
        internal static string Url(string host, string scheme) => host.Contains("://") ? host : scheme + "://" + host;
    }

    /// <summary>Reads the [Bookmarks] sections of MobaXterm.ini, .mxtsessions and .mobaconf files. Passwords are not in those lines.</summary>
    public static class MobaXtermImporter
    {
        private static readonly Regex Line = new(@"^(?<name>.*?)\s*=\s*(?:;\s*logout)?\s*#(?<icon>\d+)#(?<data>\d+%.*)$", RegexOptions.IgnoreCase);

        public static ImportResult Parse(byte[] file)
        {
            string text;
            try { text = new UTF8Encoding(false, true).GetString(file); } catch (DecoderFallbackException) { text = Encoding.Default.GetString(file); }
            var result = new ImportResult();
            Folder? folder = null; bool any = false, serial = false;
            foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
            {
                var line = raw.Trim('\r', ' ', '\t');
                if (line.StartsWith("["))
                {
                    folder = Regex.IsMatch(line, @"^\[Bookmarks(_\d+)?\]$", RegexOptions.IgnoreCase) ? result.Root : null;
                    any |= folder != null;
                    continue;
                }
                if (folder == null) continue;
                if (line.StartsWith("SubRep=", StringComparison.OrdinalIgnoreCase)) { folder = result.FolderAt(Unescape(line.Substring(7).Trim())); continue; }
                var m = Line.Match(line);
                if (!m.Success) continue;
                var groups = m.Groups["data"].Value.Split('#');
                var f = groups[0].Split('%');
                string At(int i) => i < f.Length ? Unescape(f[i]).Trim() : "";
                var name = Unescape(m.Groups["name"].Value);
                Protocol? kind = f[0] switch { "0" => Protocol.Ssh, "1" => Protocol.Telnet, "4" => Protocol.Rdp, "7" => Protocol.Sftp, "8" => Protocol.Serial, "11" => Protocol.Browser, _ => null };
                if (kind is not { } p)
                {
                    result.Skipped.Add($"{name} ({f[0] switch { "2" => "Rsh", "3" => "Xdmcp", "5" => "VNC", "6" => "FTP", "9" => Tr("Dosya"), "10" => "Shell", "12" => "Mosh", "13" => "S3", _ => Tr("tür ") + f[0] }})");
                    continue;
                }
                var s = new Session { Name = name, Protocol = p, Port = Session.DefaultPort(p) };
                if (groups.Length > 3) s.Notes = Unescape(groups[3]).Trim();
                if (p == Protocol.Serial) serial = true; // the port belongs to the old computer: automatic selection fits better
                else if (p == Protocol.Browser) s.Host = ImportResult.Url(At(1), "http");
                else
                {
                    s.Host = At(1); s.Port = ImportResult.Port(At(2), p);
                    var user = At(3);
                    // "<default>" and "[name]" refer to MobaXterm's own settings and credential store.
                    if (!user.StartsWith("<") && !user.StartsWith("[")) SetUser(s, user);
                }
                if (p != Protocol.Serial && s.Host.Length == 0) { result.Skipped.Add(name + Tr(" (adres yok)")); continue; }
                if (s.Name.Length == 0) s.Name = s.Host;
                folder.Sessions.Add(s); result.Imported++;
            }
            if (!any) throw new InvalidDataException(Tr("Bu dosyada MobaXterm oturumu bulunamadı."));
            result.Notes.Add(Tr("MobaXterm parolaları oturum dosyasında tutmaz; ilk bağlantıda sorulur ya da oturuma siz eklersiniz."));
            if (serial) result.Notes.Add(Tr("Seri oturumlar otomatik port ve 9600 hızla eklendi; hızı farklıysa düzeltin."));
            return result;
        }

        internal static void SetUser(Session s, string user)
        {
            int i = user.IndexOf('\\');
            if (s.Protocol == Protocol.Rdp && i > 0) { s.Domain = user.Substring(0, i); user = user.Substring(i + 1); }
            s.Username = user;
        }

        private static string Unescape(string s) => s.Replace("__DIEZE__", "#").Replace("__PTVIRG__", ";").Replace("__PERCENT__", "%").Replace("__PIPE__", "|").Replace("__DBLQUO__", "\"");
    }

    /// <summary>Reads mRemoteNG's confCons.xml, including encrypted passwords and fully encrypted files.</summary>
    public static class MRemoteImporter
    {
        public const string DefaultPassword = "mR3m";

        /// <exception cref="WrongPasswordException">The file has its own password and <paramref name="password"/> is not it.</exception>
        public static ImportResult Parse(byte[] file, string password)
        {
            // Old versions encrypted the whole file, header included, so it is plain Base64 text.
            var text = Encoding.ASCII.GetString(file).Trim();
            if (text.Length >= 44 && Regex.IsMatch(text, @"^[A-Za-z0-9+/\s]+=*$"))
            {
                try { file = Encoding.UTF8.GetBytes(DecryptLegacy(text, password).TrimStart('\uFEFF')); }
                catch (Exception e) when (e is CryptographicException || e is FormatException) { throw new WrongPasswordException(); }
                if (file.Length == 0 || file[0] != '<') throw new WrongPasswordException();
            }
            XElement root;
            try
            {
                using var reader = XmlReader.Create(new MemoryStream(file), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                root = XDocument.Load(reader).Root!;
            }
            catch (XmlException) { throw new InvalidDataException(Tr("Bu bir mRemoteNG bağlantı dosyası (confCons.xml) değil.")); }
            if (root.Name.LocalName != "Connections") throw new InvalidDataException(Tr("Bu bir mRemoteNG bağlantı dosyası (confCons.xml) değil."));

            var engine = (string?)root.Attribute("EncryptionEngine"); var mode = (string?)root.Attribute("BlockCipherMode");
            if (engine != null && (engine != "AES" || mode != "GCM")) throw new InvalidDataException(TrF($"Bu dosyanın şifreleme türü ({engine}/{mode}) desteklenmiyor. mRemoteNG ayarlarından AES/GCM seçip yeniden kaydedin."));
            int iterations = int.TryParse((string?)root.Attribute("KdfIterations"), out var n) ? n : 1000;
            if (iterations < 1 || iterations > 5_000_000) throw new InvalidDataException(Tr("Dosya başlığı bozuk."));
            string Decrypt(string s) => s.Length == 0 ? "" : engine != null ? DecryptGcm(s, password, iterations) : DecryptLegacy(s, password);

            if ((string?)root.Attribute("Protected") is { Length: > 0 } check)
            {
                string plain;
                try { plain = Decrypt(check); } catch (Exception e) when (e is CryptographicException || e is FormatException) { throw new WrongPasswordException(); }
                if (plain != "ThisIsProtected" && plain != "ThisIsNotProtected") throw new WrongPasswordException();
            }
            if (!root.HasElements && root.Value.Trim().Length > 0)
            {
                try { root = XElement.Parse("<Connections>" + Regex.Replace(Decrypt(root.Value.Trim()), @"^\s*<\?xml[^>]*\?>", "") + "</Connections>"); }
                catch (Exception e) when (e is CryptographicException || e is FormatException) { throw new WrongPasswordException(); }
            }

            var result = new ImportResult(); int unreadable = 0;
            Walk(root, result.Root, null);
            if (unreadable > 0) result.Notes.Add(TrF($"{unreadable} oturumun parolası çözülemedi; bağlanırken sorulur."));
            return result;

            void Walk(XElement parent, Folder folder, Dictionary<string, string>? inherited)
            {
                foreach (var node in parent.Elements().Where(e => e.Name.LocalName == "Node"))
                {
                    string Attr(string a) => (string?)node.Attribute(a) ?? "";
                    var v = new Dictionary<string, string>();
                    foreach (var key in new[] { "Username", "Password", "Domain", "Port", "Protocol" })
                        v[key] = inherited != null && Attr("Inherit" + key).Equals("true", StringComparison.OrdinalIgnoreCase) ? inherited[key] : Attr(key);
                    var name = Attr("Name");
                    if (Attr("Type") == "Container")
                    {
                        var f = new Folder { Name = name.Length > 0 ? name : Tr("Klasör") };
                        folder.Folders.Add(f);
                        Walk(node, f, v);
                        continue;
                    }
                    Protocol? kind = v["Protocol"].ToUpperInvariant() switch
                    { "RDP" => Protocol.Rdp, "SSH1" or "SSH2" => Protocol.Ssh, "TELNET" => Protocol.Telnet, "HTTP" or "HTTPS" => Protocol.Browser, _ => null };
                    var host = Attr("Hostname").Trim();
                    if (kind is not { } p || host.Length == 0) { result.Skipped.Add($"{name} ({(kind == null ? v["Protocol"] : Tr("adres yok"))})"); continue; }
                    var s = new Session { Name = name, Protocol = p, Host = host, Port = ImportResult.Port(v["Port"], p), Notes = Attr("Descr"), Domain = v["Domain"] };
                    if (p == Protocol.Browser)
                    {
                        var scheme = v["Protocol"].ToLowerInvariant();
                        bool usual = v["Port"] is "" or "0" || v["Port"] == (scheme == "https" ? "443" : "80");
                        s.Host = ImportResult.Url(usual || host.Contains(":") ? host : $"{host}:{v["Port"]}", scheme); s.Port = 0;
                    }
                    MobaXtermImporter.SetUser(s, v["Username"]);
                    try { s.Password = Decrypt(v["Password"]); } catch (Exception e) when (e is CryptographicException || e is FormatException) { unreadable++; }
                    folder.Sessions.Add(s); result.Imported++;
                }
            }
        }

        // salt(16) nonce(16) ciphertext+tag; the salt is also the authenticated data. Key: PBKDF2-SHA1.
        private static string DecryptGcm(string text, string password, int iterations)
        {
            var b = Convert.FromBase64String(text);
            if (b.Length < 48) throw new CryptographicException(Tr("Veri eksik."));
            byte[] salt = b.Take(16).ToArray(), nonce = b.Skip(16).Take(16).ToArray();
            using var kdf = new Rfc2898DeriveBytes(password.Select(c => (byte)c).ToArray(), salt, iterations);
            return Encoding.UTF8.GetString(CryptoBox.Open(kdf.GetBytes(32), nonce, b.Skip(32).ToArray(), salt));
        }

        // Before 1.75: AES-128-CBC with an MD5 key and the IV in front.
        private static string DecryptLegacy(string text, string password)
        {
            var b = Convert.FromBase64String(text);
            if (b.Length < 32) throw new CryptographicException(Tr("Veri eksik."));
            using var md5 = MD5.Create(); using var aes = Aes.Create();
            using var d = aes.CreateDecryptor(md5.ComputeHash(Encoding.UTF8.GetBytes(password)), b.Take(16).ToArray());
            return Encoding.UTF8.GetString(d.TransformFinalBlock(b, 16, b.Length - 16));
        }
    }
}
