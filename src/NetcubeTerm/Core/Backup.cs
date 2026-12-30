using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace NetcubeTerm.Core
{
    /// <summary>
    /// A backup is a zip with the vault file and, if wanted, the session logs. Both are already encrypted;
    /// it opens with the master password that was valid when it was made.
    /// </summary>
    public static class Backup
    {
        public const string Extension = ".ncbackup";
        private const string VaultEntry = "vault.ncv";
        private const int KeepAutomatic = 10;

        public static void Create(string vaultPath, string? logDir, string target, string? configDir = null, string? planDir = null)
        {
            var tmp = target + ".tmp";
            try
            {
                using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
                {
                    Add(zip, vaultPath, VaultEntry);
                    if (logDir != null && Directory.Exists(logDir)) foreach (var f in Directory.GetFiles(logDir, "*.nclog")) Add(zip, f, "logs/" + Path.GetFileName(f));
                    if (configDir != null && Directory.Exists(configDir)) foreach (var f in Directory.GetFiles(configDir, "*.nclog")) Add(zip, f, "configs/" + Path.GetFileName(f));
                    if (planDir != null && Directory.Exists(planDir)) foreach (var f in Directory.GetFiles(planDir, "*.nclog")) Add(zip, f, "plans/" + Path.GetFileName(f));
                }
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
            }
            finally { File.Delete(tmp); }
        }

        private static void Add(ZipArchive zip, string path, string name)
        {
            // Logs of open sessions are still being written.
            using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var to = zip.CreateEntry(name, CompressionLevel.NoCompression).Open(); // encrypted data does not compress
            from.CopyTo(to);
        }

        /// <summary>Opens the vault inside a backup, or a bare vault file.</summary>
        public static Vault Open(string backup, string password)
        {
            var tmp = Path.GetTempFileName();
            try
            {
                using (var fs = File.OpenRead(backup))
                {
                    bool zipped = fs.ReadByte() == 'P' && fs.ReadByte() == 'K';
                    fs.Position = 0;
                    if (!zipped) return Vault.Open(backup, password);
                    using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
                    var entry = zip.GetEntry(VaultEntry) ?? throw new InvalidDataException(Tr("Bu dosya bir NetcubeTerm yedeği değil."));
                    using var from = entry.Open(); using var to = File.Create(tmp);
                    from.CopyTo(to);
                }
                return Vault.Open(tmp, password);
            }
            finally { File.Delete(tmp); }
        }

        /// <summary>Copies logs that are not here yet, re-encrypting them when the backup comes from another vault.</summary>
        public static int RestoreLogs(string backup, Vault source, Vault target, string logDir, string kind = "logs")
        {
            using var fs = File.OpenRead(backup);
            if (fs.ReadByte() != 'P') return 0;
            fs.Position = 0;
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            Directory.CreateDirectory(logDir);
            int count = 0;
            foreach (var e in zip.Entries.Where(e => e.FullName == kind + "/" + e.Name && System.Text.RegularExpressions.Regex.IsMatch(e.Name, @"^[\w\-]+\.nclog$")))
            {
                var final = Path.Combine(logDir, e.Name);
                if (File.Exists(final)) continue;
                string raw = final + ".raw", part = final + ".part";
                try
                {
                    using (var from = e.Open()) using (var to = File.Create(raw)) from.CopyTo(to);
                    if (source.SharesKeyWith(target)) File.Move(raw, final);
                    else { SessionLogReader.Reencrypt(source, raw, target, part); File.Move(part, final); }
                    count++;
                }
                finally { File.Delete(raw); File.Delete(part); }
            }
            return count;
        }

        /// <summary>One copy per day of use, the newest ten kept. Guards against mistakes, not against losing the disk.</summary>
        public static void Automatic(string vaultPath, string directory, bool afterPasswordChange = false)
        {
            Directory.CreateDirectory(directory);
            // Older copies would still open with the previous password.
            if (afterPasswordChange) foreach (var f in Directory.GetFiles(directory, "oto-*" + Extension)) File.Delete(f);
            var today = Path.Combine(directory, $"oto-{DateTime.Now:yyyyMMdd}{Extension}");
            if (!File.Exists(today)) Create(vaultPath, null, today);
            foreach (var f in Directory.GetFiles(directory, "oto-*" + Extension).OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeepAutomatic)) File.Delete(f);
        }
    }
}
