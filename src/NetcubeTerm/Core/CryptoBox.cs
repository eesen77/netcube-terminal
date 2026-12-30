using System;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;

namespace NetcubeTerm.Core
{
    /// <summary>Thin wrappers: AES-256-GCM, HKDF-SHA256, Argon2id.</summary>
    public static class CryptoBox
    {
        public const int KeySize = 32, NonceSize = 12, TagSize = 16, SaltSize = 16;

        public static byte[] Random(int n)
        {
            var b = new byte[n];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        public static byte[] Seal(byte[] key, byte[] nonce, byte[] plain, byte[] aad) => Run(true, key, nonce, plain, aad);

        /// <exception cref="CryptographicException">Wrong key or tampered data.</exception>
        public static byte[] Open(byte[] key, byte[] nonce, byte[] cipher, byte[] aad)
        {
            try { return Run(false, key, nonce, cipher, aad); }
            catch (CryptoException e) { throw new CryptographicException(Tr("Veri doğrulanamadı."), e); }
        }

        private static byte[] Run(bool encrypt, byte[] key, byte[] nonce, byte[] input, byte[] aad)
        {
            var gcm = new GcmBlockCipher(new AesEngine());
            gcm.Init(encrypt, new AeadParameters(new KeyParameter(key), TagSize * 8, nonce, aad));
            var output = new byte[gcm.GetOutputSize(input.Length)];
            int n = gcm.ProcessBytes(input, 0, input.Length, output, 0);
            gcm.DoFinal(output, n);
            return output;
        }

        public static byte[] DeriveSubkey(byte[] key, byte[]? salt, string purpose)
        {
            var hkdf = new HkdfBytesGenerator(new Sha256Digest());
            hkdf.Init(new HkdfParameters(key, salt, Encoding.ASCII.GetBytes(purpose)));
            var o = new byte[KeySize];
            hkdf.GenerateBytes(o, 0, o.Length);
            return o;
        }

        public static byte[] Argon2id(string password, byte[] salt, int memoryKb, int iterations, int parallelism)
        {
            var pw = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
            try
            {
                var gen = new Argon2BytesGenerator();
                gen.Init(new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
                    .WithVersion(Argon2Parameters.Version13).WithSalt(salt)
                    .WithMemoryAsKB(memoryKb).WithIterations(iterations).WithParallelism(parallelism).Build());
                var o = new byte[KeySize];
                gen.GenerateBytes(pw, o);
                return o;
            }
            finally { Array.Clear(pw, 0, pw.Length); }
        }
    }
}
