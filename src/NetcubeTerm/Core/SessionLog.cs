using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace NetcubeTerm.Core
{
    public sealed class LogInfo
    {
        public string Path = "";
        public string Name { get; set; } = "";
        public string Endpoint { get; set; } = "";
        public DateTime Started { get; set; }
        public long Size { get; set; }
        public string SizeText => FormatSize(Size);
        public static string FormatSize(long b) => b < 1024 ? b + " B" : b < 1 << 20 ? $"{b / 1024.0:0.0} KB"
            : b < 1 << 30 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.00} GB";
    }

    public enum LogRecordType : byte { Info = 1, Output = 2, Resize = 3, End = 4, Time = 5 }

    public struct LogRecord { public LogRecordType Type; public byte[] Data; }

    /// <summary>
    /// Append-only encrypted terminal output. File: magic(8) salt(16), then records of length(4) + AES-GCM ciphertext.
    /// The nonce is the record index and the key is unique per file, so records cannot be reordered or dropped
    /// unnoticed; a missing End record shows the file was cut short.
    /// </summary>
    public sealed class SessionLogWriter : IDisposable
    {
        internal static readonly byte[] Magic = Encoding.ASCII.GetBytes("NCLOG001");
        private const int FlushBytes = 32 * 1024;
        private readonly object _lock = new();
        private readonly FileStream _file;
        private readonly byte[] _key;
        private readonly MemoryStream _pending = new();
        private readonly Timer _timer;
        private long _index;
        private DateTime _stamped;
        private bool _closed;

        public string Path { get; }

        /// <summary>Raised once if writing fails (for example, the disk is full). Logging stops.</summary>
        public event Action<string>? Failed;

        public SessionLogWriter(Vault vault, string directory, string name, string endpoint)
        {
            Directory.CreateDirectory(directory);
            var now = DateTime.Now;
            // No host or session name in the file name: that would leak outside the encryption.
            var path = System.IO.Path.Combine(directory, $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N").Substring(0, 8)}.nclog");
            var salt = CryptoBox.Random(CryptoBox.SaltSize);
            _key = vault.LogKey(salt); Path = path;
            _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            _file.Write(Magic, 0, Magic.Length);
            _file.Write(salt, 0, salt.Length);
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) { w.Write(now.ToUniversalTime().Ticks); w.Write(name); w.Write(endpoint); }
                WriteRecord(LogRecordType.Info, ms.ToArray());
            }
            _file.Flush();
            _timer = new Timer(_ => Guarded(FlushPending), null, 2000, 2000);
        }

        public void Output(byte[] data) => Guarded(() =>
        {
            var now = DateTime.UtcNow;
            if ((now - _stamped).TotalSeconds >= 1)
            {
                FlushPending();
                WriteRecord(LogRecordType.Time, BitConverter.GetBytes(now.Ticks));
                _stamped = now;
            }
            _pending.Write(data, 0, data.Length);
            if (_pending.Length >= FlushBytes) FlushPending();
        });

        public void Resize(int cols, int rows) => Guarded(() =>
        {
            FlushPending();
            WriteRecord(LogRecordType.Resize, Vault.Concat(BitConverter.GetBytes(cols), BitConverter.GetBytes(rows)));
        });

        private void Guarded(Action action)
        {
            string? error = null;
            lock (_lock)
            {
                if (_closed) return;
                try { action(); }
                catch (Exception e) { _closed = true; _timer.Dispose(); _file.Dispose(); error = e.Message; }
            }
            if (error != null) Failed?.Invoke(error);
        }

        private void FlushPending()
        {
            if (_pending.Length == 0) return;
            WriteRecord(LogRecordType.Output, _pending.ToArray());
            _pending.SetLength(0);
            _file.Flush();
        }

        private void WriteRecord(LogRecordType type, byte[] data)
        {
            var cipher = CryptoBox.Seal(_key, Nonce(_index++), Vault.Concat(new[] { (byte)type }, data), Magic);
            _file.Write(BitConverter.GetBytes(cipher.Length), 0, 4);
            _file.Write(cipher, 0, cipher.Length);
        }

        internal static byte[] Nonce(long index)
        {
            var n = new byte[CryptoBox.NonceSize];
            Buffer.BlockCopy(BitConverter.GetBytes(index), 0, n, 4, 8);
            return n;
        }

        public void Dispose() => Guarded(() =>
        {
            FlushPending();
            WriteRecord(LogRecordType.End, new byte[0]);
            _closed = true;
            _timer.Dispose();
            _file.Dispose();
            Array.Clear(_key, 0, _key.Length);
        });
    }

    public static class SessionLogReader
    {
        private const int MaxRecord = 64 * 1024 * 1024;

        /// <summary>Yields verified records. Ends without an End record if the file was cut or altered.</summary>
        public static IEnumerable<LogRecord> Read(Vault vault, string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = ReadExact(fs, 8 + CryptoBox.SaltSize);
            if (head == null || Encoding.ASCII.GetString(head, 0, 8) != "NCLOG001") yield break;
            var salt = new byte[CryptoBox.SaltSize];
            Buffer.BlockCopy(head, 8, salt, 0, salt.Length);
            var key = vault.LogKey(salt);
            for (long i = 0; ; i++)
            {
                var lenBytes = ReadExact(fs, 4);
                if (lenBytes == null) yield break;
                int len = BitConverter.ToInt32(lenBytes, 0);
                if (len <= CryptoBox.TagSize || len > MaxRecord || len > fs.Length - fs.Position) yield break;
                var cipher = ReadExact(fs, len);
                if (cipher == null) yield break;
                byte[] plain;
                try { plain = CryptoBox.Open(key, SessionLogWriter.Nonce(i), cipher, SessionLogWriter.Magic); }
                catch (CryptographicException) { yield break; }
                var data = new byte[plain.Length - 1];
                Buffer.BlockCopy(plain, 1, data, 0, data.Length);
                var type = (LogRecordType)plain[0];
                yield return new LogRecord { Type = type, Data = data };
                if (type == LogRecordType.End) yield break;
            }
        }

        /// <summary>Rewrites a log for another vault. A cut log stays recognisable as cut.</summary>
        public static void Reencrypt(Vault source, string from, Vault target, string to)
        {
            var salt = CryptoBox.Random(CryptoBox.SaltSize);
            var key = target.LogKey(salt);
            using var f = File.Create(to);
            f.Write(SessionLogWriter.Magic, 0, SessionLogWriter.Magic.Length); f.Write(salt, 0, salt.Length);
            long i = 0;
            foreach (var r in Read(source, from))
            {
                var c = CryptoBox.Seal(key, SessionLogWriter.Nonce(i++), Vault.Concat(new[] { (byte)r.Type }, r.Data), SessionLogWriter.Magic);
                f.Write(BitConverter.GetBytes(c.Length), 0, 4); f.Write(c, 0, c.Length);
            }
        }

        public static List<LogInfo> List(Vault vault, string directory)
        {
            var result = new List<LogInfo>();
            if (!Directory.Exists(directory)) return result;
            foreach (var path in Directory.GetFiles(directory, "*.nclog"))
            {
                try
                {
                    foreach (var r in Read(vault, path))
                    {
                        if (r.Type != LogRecordType.Info) break;
                        using var br = new BinaryReader(new MemoryStream(r.Data), Encoding.UTF8);
                        result.Add(new LogInfo
                        {
                            Path = path, Started = new DateTime(br.ReadInt64(), DateTimeKind.Utc).ToLocalTime(),
                            Name = br.ReadString(), Endpoint = br.ReadString(), Size = new FileInfo(path).Length
                        });
                        break;
                    }
                }
                catch (IOException) { }
            }
            result.Sort((a, b) => b.Started.CompareTo(a.Started));
            return result;
        }

        /// <summary>Plain text of a log. With stamps, each line starts with the time its first character arrived. Null when the log has no times (made before 0.5).</summary>
        public static string? ToText(Vault vault, string path, bool stamps)
        {
            using var raw = new MemoryStream();
            string stamp = ""; bool start = true;
            foreach (var r in Read(vault, path))
            {
                if (r.Type == LogRecordType.Time) stamp = new DateTime(BitConverter.ToInt64(r.Data, 0), DateTimeKind.Utc).ToLocalTime().ToString("'['yyyy-MM-dd HH:mm:ss'] '");
                if (r.Type != LogRecordType.Output) continue;
                if (!stamps) { raw.Write(r.Data, 0, r.Data.Length); continue; }
                if (stamp.Length == 0) return null;
                foreach (var b in r.Data)
                {
                    if (start) { raw.Write(Encoding.ASCII.GetBytes(stamp), 0, stamp.Length); start = false; }
                    raw.WriteByte(b);
                    if (b == 10) start = true;
                }
            }
            return StripAnsi(Encoding.UTF8.GetString(raw.GetBuffer(), 0, (int)raw.Length));
        }

        private static readonly Regex Ansi = new(
            @"\x1B(?:\][^\x07\x1B]*(?:\x07|\x1B\\)|[PX^_][^\x1B]*\x1B\\|\[[0-?]*[ -/]*[@-~]|[ -/]+[0-~]|[0-~])|[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]",
            RegexOptions.Compiled);

        public static string StripAnsi(string text) => Ansi.Replace(text, "").Replace("\r\n", "\n").Replace("\r", "").Replace("\n", "\r\n");

        private static byte[]? ReadExact(Stream s, int n)
        {
            var b = new byte[n];
            for (int o = 0; o < n;) { int r = s.Read(b, o, n - o); if (r <= 0) return null; o += r; }
            return b;
        }
    }
}
