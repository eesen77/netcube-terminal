using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace NetcubeTerm.Core
{
    public sealed class WrongPasswordException : Exception
    {
        public WrongPasswordException() : base(Tr("Ana parola yanlış ya da kasa dosyası bozulmuş.")) { }
    }

    /// <summary>
    /// Encrypted container for all sessions. A random data key encrypts the content; the master password
    /// (through Argon2id) only wraps that key, so changing the password keeps old session logs readable.
    /// Layout: magic(8) mem(4) iter(4) par(4) salt(16) | wrapNonce(12) wrappedKey(48) | dataNonce(12) ciphertext
    /// </summary>
    public sealed class Vault
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("NCVAULT1");
        private const int HeaderSize = 8 + 12 + CryptoBox.SaltSize;
        private const int WrappedSize = CryptoBox.KeySize + CryptoBox.TagSize;
        private const int PrefixSize = HeaderSize + CryptoBox.NonceSize + WrappedSize + CryptoBox.NonceSize;
        private const int MemoryKb = 64 * 1024, Iterations = 3, Parallelism = 4;

        private readonly string _path;
        private readonly byte[] _dataKey;
        private byte[] _keyBlock; // header + wrapNonce + wrappedKey

        public VaultData Data { get; }

        private Vault(string path, byte[] dataKey, byte[] keyBlock, VaultData data)
        { _path = path; _dataKey = dataKey; _keyBlock = keyBlock; Data = data; }

        public static Vault Create(string path, string password)
        {
            if (File.Exists(path)) throw new IOException(Tr("Kasa dosyası zaten var."));
            var key = CryptoBox.Random(CryptoBox.KeySize);
            var v = new Vault(path, key, WrapKey(key, password), new VaultData());
            v.Save();
            return v;
        }

        public static Vault Open(string path, string password)
        {
            var file = File.ReadAllBytes(path);
            if (file.Length < PrefixSize + CryptoBox.TagSize || !StartsWith(file, Magic))
                throw new InvalidDataException(Tr("Bu dosya bir NetcubeTerm kasası değil ya da eksik."));
            var dataKey = UnwrapKey(file, password);
            byte[] json;
            try
            {
                json = CryptoBox.Open(CryptoBox.DeriveSubkey(dataKey, null, "vault-data"),
                    Slice(file, PrefixSize - CryptoBox.NonceSize, CryptoBox.NonceSize),
                    Slice(file, PrefixSize, file.Length - PrefixSize), Slice(file, 0, PrefixSize));
            }
            catch (CryptographicException) { throw new InvalidDataException(Tr("Parola doğru, ancak kasa içeriği bozulmuş.")); }
            using var ms = new MemoryStream(json);
            var data = (VaultData)Serializer().ReadObject(ms)!;
            Array.Clear(json, 0, json.Length);
            return new Vault(path, dataKey, Slice(file, 0, PrefixSize - CryptoBox.NonceSize), data);
        }

        public void Save()
        {
            using var ms = new MemoryStream();
            Serializer().WriteObject(ms, Data);
            var json = ms.ToArray();
            var nonce = CryptoBox.Random(CryptoBox.NonceSize);
            var prefix = Concat(_keyBlock, nonce);
            var cipher = CryptoBox.Seal(CryptoBox.DeriveSubkey(_dataKey, null, "vault-data"), nonce, json, prefix);
            Array.Clear(json, 0, json.Length);

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(prefix, 0, prefix.Length);
                fs.Write(cipher, 0, cipher.Length);
                fs.Flush(true);
            }
            if (File.Exists(_path)) File.Replace(tmp, _path, BackupPath);
            else File.Move(tmp, _path);
        }

        private string BackupPath => _path + ".bak";

        public void ChangePassword(string current, string next)
        {
            UnwrapKey(_keyBlock, current);
            var old = _keyBlock;
            _keyBlock = WrapKey(_dataKey, next);
            try { Save(); } catch { _keyBlock = old; throw; }
            // The backup still opens with the old password.
            File.Delete(BackupPath);
        }

        /// <summary>Throws unless this is the master password.</summary>
        public void CheckPassword(string password) { var k = UnwrapKey(_keyBlock, password); Array.Clear(k, 0, k.Length); }

        public bool SharesKeyWith(Vault other) => System.Linq.Enumerable.SequenceEqual(_dataKey, other._dataKey);

        /// <summary>Key for a single log file, unique per salt.</summary>
        public byte[] LogKey(byte[] salt) => CryptoBox.DeriveSubkey(_dataKey, salt, "session-log");

        private static byte[] WrapKey(byte[] dataKey, string password)
        {
            var salt = CryptoBox.Random(CryptoBox.SaltSize);
            var header = Concat(Magic, BitConverter.GetBytes(MemoryKb), BitConverter.GetBytes(Iterations),
                BitConverter.GetBytes(Parallelism), salt);
            var kek = CryptoBox.Argon2id(password, salt, MemoryKb, Iterations, Parallelism);
            var nonce = CryptoBox.Random(CryptoBox.NonceSize);
            return Concat(header, nonce, CryptoBox.Seal(kek, nonce, dataKey, header));
        }

        private static byte[] UnwrapKey(byte[] block, string password)
        {
            int mem = BitConverter.ToInt32(block, 8), iter = BitConverter.ToInt32(block, 12), par = BitConverter.ToInt32(block, 16);
            // The header is read before it can be authenticated: bound the cost it may ask for.
            if (mem < 8 * 1024 || mem > 1024 * 1024 || iter < 1 || iter > 20 || par < 1 || par > 16)
                throw new InvalidDataException(Tr("Kasa başlığı bozulmuş."));
            var kek = CryptoBox.Argon2id(password, Slice(block, 20, CryptoBox.SaltSize), mem, iter, par);
            try
            {
                return CryptoBox.Open(kek, Slice(block, HeaderSize, CryptoBox.NonceSize),
                    Slice(block, HeaderSize + CryptoBox.NonceSize, WrappedSize), Slice(block, 0, HeaderSize));
            }
            catch (CryptographicException) { throw new WrongPasswordException(); }
        }

        private static DataContractJsonSerializer Serializer() => new(typeof(VaultData));
        private static bool StartsWith(byte[] a, byte[] p) { for (int i = 0; i < p.Length; i++) if (a[i] != p[i]) return false; return true; }
        private static byte[] Slice(byte[] a, int o, int n) { var r = new byte[n]; Buffer.BlockCopy(a, o, r, 0, n); return r; }
        internal static byte[] Concat(params byte[][] parts)
        {
            int n = 0; foreach (var p in parts) n += p.Length;
            var r = new byte[n]; n = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, n, p.Length); n += p.Length; }
            return r;
        }
    }
}
