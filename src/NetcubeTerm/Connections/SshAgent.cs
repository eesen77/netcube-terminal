using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Security;

namespace NetcubeTerm.Connections
{
    /// <summary>A key that stays in the agent; only signatures come out.</summary>
    public sealed class AgentKey : HostAlgorithm
    {
        private readonly Func<byte[], byte[]> _ask; private readonly uint _flags;
        public AgentKey(string algorithm, byte[] blob, uint flags, Func<byte[], byte[]> ask) : base(algorithm) { Data = blob; _flags = flags; _ask = ask; }
        public override byte[] Data { get; }
        public override byte[] Sign(byte[] data) => SshAgent.Sign(_ask, Data, data, _flags);
        public override bool VerifySignature(byte[] data, byte[] signature) => throw new NotSupportedException();
    }

    /// <summary>Client for the OpenSSH agent of Windows and for Pageant.</summary>
    public sealed class SshAgent : IPrivateKeySource
    {
        private const int MaxMessage = 256 * 1024;
        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; }
        private SshAgent(List<HostAlgorithm> algorithms) => HostKeyAlgorithms = algorithms;

        /// <summary>One source per key of the first agent that has any.</summary>
        public static List<SshAgent> Keys()
        {
            foreach (var ask in new Func<byte[], byte[]>[] { OpenSsh, Pageant })
                try { var keys = Keys(ask); if (keys.Count > 0) return keys; }
                catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException || e is InvalidDataException) { }
            return new List<SshAgent>();
        }

        public static List<SshAgent> Keys(Func<byte[], byte[]> ask)
        {
            var r = new Reader(ask(new byte[] { 11 }));
            if (r.Byte() != 12) throw new InvalidDataException(Tr("SSH Agent anahtarları listelemedi."));
            var result = new List<SshAgent>();
            for (uint n = r.UInt(); n > 0; n--)
            {
                var blob = r.String(); r.String(); // comment
                var type = Encoding.ASCII.GetString(new Reader(blob).String());
                // RSA keys sign with SHA-2; plain ssh-rsa (SHA-1) is only for servers that know nothing else.
                result.Add(new SshAgent(type == "ssh-rsa"
                    ? new List<HostAlgorithm> { new AgentKey("rsa-sha2-512", blob, 4, ask), new AgentKey("rsa-sha2-256", blob, 2, ask), new AgentKey("ssh-rsa", blob, 0, ask) }
                    : new List<HostAlgorithm> { new AgentKey(type, blob, 0, ask) }));
            }
            return result;
        }

        internal static byte[] Sign(Func<byte[], byte[]> ask, byte[] blob, byte[] data, uint flags)
        {
            var r = new Reader(ask(new byte[] { 13 }.Concat(Field(blob)).Concat(Field(data)).Concat(UInt(flags)).ToArray()));
            if (r.Byte() != 14) throw new InvalidDataException(Tr("SSH Agent imzalamayı reddetti."));
            return r.String();
        }

        private static byte[] UInt(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        private static byte[] Field(byte[] b) => UInt((uint)b.Length).Concat(b).ToArray();

        private sealed class Reader
        {
            private readonly byte[] _b; private int _p;
            public Reader(byte[] b) => _b = b;
            private void Need(long n) { if (n < 0 || n > _b.Length - _p) throw new InvalidDataException(Tr("SSH Agent yanıtı bozuk.")); }
            public byte Byte() { Need(1); return _b[_p++]; }
            public uint UInt() { Need(4); _p += 4; return (uint)(_b[_p - 4] << 24 | _b[_p - 3] << 16 | _b[_p - 2] << 8 | _b[_p - 1]); }
            public byte[] String() { long n = UInt(); Need(n); var s = new byte[n]; Buffer.BlockCopy(_b, _p, s, 0, (int)n); _p += (int)n; return s; }
        }

        // ---- Transports: message without length in, answer without length out ----

        private static byte[] OpenSsh(byte[] message)
        {
            using var pipe = new NamedPipeClientStream(".", "openssh-ssh-agent", PipeDirection.InOut);
            pipe.Connect(500);
            var m = Field(message);
            pipe.Write(m, 0, m.Length); pipe.Flush();
            return ReadExact(pipe, Length(ReadExact(pipe, 4)));
        }

        private static int Length(byte[] b)
        {
            uint n = new Reader(b).UInt();
            if (n == 0 || n > MaxMessage) throw new InvalidDataException(Tr("SSH Agent yanıtı bozuk."));
            return (int)n;
        }

        private static byte[] ReadExact(Stream s, int n)
        {
            var b = new byte[n];
            for (int o = 0; o < n;) { int r = s.Read(b, o, n - o); if (r <= 0) throw new EndOfStreamException(); o += r; }
            return b;
        }

        [StructLayout(LayoutKind.Sequential)] private struct CopyData { public IntPtr Id; public int Size; public IntPtr Data; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr w, int msg, IntPtr wp, ref CopyData lp, int flags, int timeout, out IntPtr result);

        private static byte[] Pageant(byte[] message)
        {
            const int size = 8192;
            var window = FindWindow("Pageant", "Pageant");
            if (window == IntPtr.Zero) throw new IOException(Tr("Pageant çalışmıyor."));
            var m = Field(message);
            if (m.Length > size) throw new InvalidDataException(Tr("İstek Pageant için çok büyük."));
            var name = "PageantRequest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            using var map = MemoryMappedFile.CreateNew(name, size);
            using var view = map.CreateViewStream();
            view.Write(m, 0, m.Length);
            var ansi = Marshal.StringToHGlobalAnsi(name);
            try
            {
                var cd = new CopyData { Id = new IntPtr(0x804e50ba), Size = name.Length + 1, Data = ansi };
                // Long timeout: Pageant may ask the user to confirm.
                if (SendMessageTimeout(window, 0x4A, IntPtr.Zero, ref cd, 0, 60000, out var ok) == IntPtr.Zero || ok == IntPtr.Zero) throw new IOException(Tr("Pageant yanıt vermedi."));
            }
            finally { Marshal.FreeHGlobal(ansi); }
            view.Position = 0;
            return ReadExact(view, Math.Min(size - 4, Length(ReadExact(view, 4))));
        }
    }
}
