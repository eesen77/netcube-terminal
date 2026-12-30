using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NetcubeTerm.Connections
{
    public sealed class VncAuthException : Exception { public VncAuthException(string message) : base(message) { } }

    /// <summary>
    /// RFB (VNC) 3.3 to 3.8 client with Raw, CopyRect, Hextile and ZRLE. Everything the server sends is checked
    /// against the frame size, because it is untrusted. The protocol itself is not encrypted.
    /// </summary>
    public sealed class VncClient : IDisposable
    {
        private const int MaxPixels = 64 * 1024 * 1024;
        private readonly TcpClient _tcp;
        private readonly object _send = new();
        private Stream _in = Stream.Null; private Stream? _out;
        private readonly Feeder _feeder = new(); private DeflateStream? _inflate;
        private volatile bool _disposed;
        private int _x0, _y0, _x1, _y1;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public string Name { get; private set; } = "";
        /// <summary>0x00RRGGBB, row by row. Lock <see cref="FrameLock"/> while reading.</summary>
        public int[] Frame { get; private set; } = new int[0];
        public object FrameLock { get; } = new();

        /// <summary>Changed area (x, y, width, height). The next update is only sent after <see cref="RequestUpdate"/>.</summary>
        public event Action<int, int, int, int>? Updated;
        public event Action? Resized;
        public event Action<string>? ClipboardText;
        public event Action<string>? Closed;

        public VncClient()
        {
            _tcp = new TcpClient(AddressFamily.InterNetworkV6) { NoDelay = true };
            _tcp.Client.DualMode = true;
        }

        /// <param name="password">Asked only when the server wants one; null cancels.</param>
        public void Connect(string host, int port, Func<string?> password)
        {
            if (!_tcp.ConnectAsync(host, port).Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException(Tr("Sunucu yanıt vermedi (zaman aşımı)."));
            var net = _tcp.GetStream();
            net.ReadTimeout = 20000;
            _out = net; _in = new BufferedStream(net, 64 * 1024);
            Handshake(password);
            net.ReadTimeout = Timeout.Infinite;
            _tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }

        /// <summary>Starts receiving; call after subscribing to the events.</summary>
        public void Start()
        {
            new Thread(ReadLoop) { IsBackground = true, Name = "vnc-read" }.Start();
            RequestUpdate(false);
        }

        private void Handshake(Func<string?> password)
        {
            var hello = Encoding.ASCII.GetString(Bytes(12));
            if (!hello.StartsWith("RFB ", StringComparison.Ordinal) || !int.TryParse(hello.Substring(8, 3), out var minor)) throw new InvalidDataException(Tr("Bu bir VNC sunucusu değil."));
            if (hello.Substring(4, 3) != "003") minor = 8; // 4.x and 5.x servers accept 3.8
            minor = minor >= 8 ? 8 : minor == 7 ? 7 : 3;
            Write(Encoding.ASCII.GetBytes($"RFB 003.00{minor}\n"));
            int type;
            if (minor == 3) { type = (int)U32(); if (type == 0) throw new IOException(Tr("Sunucu reddetti: ") + Reason()); }
            else
            {
                int n = U8();
                if (n == 0) throw new IOException(Tr("Sunucu reddetti: ") + Reason());
                var types = Bytes(n);
                type = types.Contains((byte)1) ? 1 : types.Contains((byte)2) ? 2 : throw new NotSupportedException(TrF($"Sunucu desteklenmeyen bir güvenlik türü istiyor ({string.Join(", ", types)}). Sunucuda \"VNC parolası\" doğrulamasını açın."));
                Write(new[] { (byte)type });
            }
            if (type == 2)
            {
                var challenge = Bytes(16);
                // The user may take a while; servers have their own limit.
                var pw = password() ?? throw new OperationCanceledException(Tr("Bağlantı iptal edildi."));
                Write(Encrypt(challenge, pw));
            }
            else if (type != 1) throw new NotSupportedException(TrF($"Sunucu desteklenmeyen bir güvenlik türü istiyor ({type})."));
            if (type == 2 || minor == 8)
                if (U32() != 0) throw new VncAuthException(minor == 8 ? Tr("Giriş reddedildi: ") + Reason() : Tr("Giriş reddedildi."));
            Write(new byte[] { 1 }); // share the desktop with other viewers
            int w = U16(), h = U16();
            Bytes(16); // the server's own pixel format, replaced below
            Name = Text((int)Math.Min(U32(), 4096));
            SetSize(w, h);
            // 32 bit, depth 24, little endian, true colour, max 255, shifts 16/8/0: the byte order of a WPF bitmap
            Write(new byte[] { 0, 0, 0, 0, 32, 24, 0, 1, 0, 255, 0, 255, 0, 255, 16, 8, 0, 0, 0, 0 });
            var encodings = new[] { 1, 16, 5, 0, -223 }; // CopyRect, ZRLE, Hextile, Raw, desktop size
            Write(new byte[] { 2, 0, 0, (byte)encodings.Length }.Concat(encodings.SelectMany(e => new[] { (byte)(e >> 24), (byte)(e >> 16), (byte)(e >> 8), (byte)e })).ToArray());
        }

        /// <summary>VNC authentication: DES with the password as key, bits of each byte mirrored.</summary>
        public static byte[] Encrypt(byte[] challenge, string password)
        {
            var key = new byte[8]; var pw = Encoding.GetEncoding(28591).GetBytes(password);
            for (int i = 0; i < 8 && i < pw.Length; i++) for (int b = 0; b < 8; b++) if ((pw[i] & 1 << b) != 0) key[i] |= (byte)(128 >> b);
            // BouncyCastle, because .NET refuses weak keys such as an empty password.
            var des = new Org.BouncyCastle.Crypto.Engines.DesEngine();
            des.Init(true, new Org.BouncyCastle.Crypto.Parameters.KeyParameter(key));
            var r = new byte[16];
            des.ProcessBlock(challenge, 0, r, 0); des.ProcessBlock(challenge, 8, r, 8);
            return r;
        }

        private void SetSize(int w, int h)
        {
            if (w < 1 || h < 1 || (long)w * h > MaxPixels) throw new InvalidDataException(TrF($"Geçersiz ekran boyutu: {w}×{h}"));
            lock (FrameLock) { Width = w; Height = h; Frame = new int[w * h]; }
        }

        private void ReadLoop()
        {
            string reason = Tr("Sunucu bağlantıyı kapattı.");
            try
            {
                while (!_disposed)
                    switch (U8())
                    {
                        case 0: Update(); break;
                        case 1: Bytes(3); Skip(U16() * 6); break; // colour map: not used with true colour
                        case 2: break; // bell
                        case 3: Bytes(3); { uint n = U32(); var t = Text((int)Math.Min(n, 1 << 20)); Skip(n - Math.Min(n, 1 << 20)); ClipboardText?.Invoke(t.Replace("\r\n", "\n").Replace("\n", "\r\n")); } break;
                        case var m: throw new InvalidDataException(TrF($"Bilinmeyen VNC iletisi ({m})."));
                    }
            }
            catch (EndOfStreamException) { }
            catch (Exception e) { reason = e.Message; }
            if (!_disposed) Closed?.Invoke(reason);
        }

        private void Update()
        {
            U8(); int count = U16(); bool resized = false;
            _x0 = _y0 = int.MaxValue; _x1 = _y1 = 0;
            for (; count > 0; count--)
            {
                int x = U16(), y = U16(), w = U16(), h = U16(), encoding = (int)U32();
                if (encoding == -223) { SetSize(w, h); resized = true; Resized?.Invoke(); continue; }
                if (x + w > Width || y + h > Height) throw new InvalidDataException(Tr("VNC sunucusu ekran dışına çizmek istedi."));
                if (w == 0 || h == 0) { if (encoding == 16) Skip(U32()); else if (encoding == 1) Bytes(4); continue; }
                switch (encoding)
                {
                    case 0: Raw(x, y, w, h); break;
                    case 1: Copy(U16(), U16(), x, y, w, h); break;
                    case 5: Hextile(x, y, w, h); break;
                    case 16: Zrle(x, y, w, h); break;
                    default: throw new InvalidDataException(TrF($"Bilinmeyen VNC kodlaması ({encoding})."));
                }
                _x0 = Math.Min(_x0, x); _y0 = Math.Min(_y0, y); _x1 = Math.Max(_x1, x + w); _y1 = Math.Max(_y1, y + h);
            }
            if (resized) { _x0 = _y0 = 0; _x1 = Width; _y1 = Height; RequestUpdate(false); }
            if (_x1 > _x0) Updated?.Invoke(_x0, _y0, _x1 - _x0, _y1 - _y0); else RequestUpdate(true);
        }

        // ---- Encodings ----

        private void Raw(int x, int y, int w, int h)
        {
            var row = new byte[w * 4];
            for (int i = 0; i < h; i++) { Fill(row, row.Length); lock (FrameLock) Buffer.BlockCopy(row, 0, Frame, ((y + i) * Width + x) * 4, row.Length); }
        }

        private void Copy(int sx, int sy, int x, int y, int w, int h)
        {
            if (sx + w > Width || sy + h > Height) throw new InvalidDataException(Tr("VNC sunucusu ekran dışından kopyalamak istedi."));
            lock (FrameLock)
                for (int i = 0; i < h; i++)
                {
                    int r = sy < y ? h - 1 - i : i; // rows can overlap; Array.Copy handles overlap inside a row
                    Array.Copy(Frame, (sy + r) * Width + sx, Frame, (y + r) * Width + x, w);
                }
        }

        private void Box(int x, int y, int w, int h, int color) { for (int j = y; j < y + h; j++) for (int i = j * Width + x, end = i + w; i < end; i++) Frame[i] = color; }

        private int Pixel() { var b = Bytes(4); return b[0] | b[1] << 8 | b[2] << 16; }

        private void Hextile(int x, int y, int w, int h)
        {
            int back = 0, fore = 0;
            for (int ty = y; ty < y + h; ty += 16)
                for (int tx = x; tx < x + w; tx += 16)
                {
                    int tw = Math.Min(16, x + w - tx), th = Math.Min(16, y + h - ty), flags = U8();
                    if ((flags & 1) != 0) { Raw(tx, ty, tw, th); continue; }
                    if ((flags & 2) != 0) back = Pixel();
                    if ((flags & 4) != 0) fore = Pixel();
                    lock (FrameLock) Box(tx, ty, tw, th, back);
                    for (int n = (flags & 8) != 0 ? U8() : 0; n > 0; n--)
                    {
                        int color = (flags & 16) != 0 ? Pixel() : fore, p = U8(), s = U8();
                        int bx = p >> 4, by = p & 15, bw = (s >> 4) + 1, bh = (s & 15) + 1;
                        if (bx + bw > tw || by + bh > th) throw new InvalidDataException(Tr("VNC verisi bozuk (Hextile)."));
                        lock (FrameLock) Box(tx + bx, ty + by, bw, bh, color);
                    }
                }
        }

        private void Zrle(int x, int y, int w, int h)
        {
            uint length = U32();
            if (length > MaxPixels) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
            var data = Bytes((int)length);
            // One zlib stream runs through the whole connection; its two byte header comes once.
            if (_inflate == null)
            {
                if (data.Length < 2) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
                _feeder.Set(data, 2); _inflate = new DeflateStream(_feeder, CompressionMode.Decompress);
            }
            else _feeder.Set(data, 0);
            long limit = (long)w * h * 5 + 4096; // more than any valid content
            using var ms = new MemoryStream(); var buf = new byte[32 * 1024]; int got;
            while ((got = _inflate.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, got); if (ms.Length > limit) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE).")); }
            lock (FrameLock) ZrleTiles(ms.GetBuffer(), (int)ms.Length, x, y, w, h);
        }

        private void ZrleTiles(byte[] d, int size, int x, int y, int w, int h)
        {
            int p = 0;
            int Next() => p < size ? d[p++] : throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
            int Color() { int b = Next(), g = Next(); return b | g << 8 | Next() << 16; }
            int Run() { int n = 1, b; do n += b = Next(); while (b == 255); return n; }
            var palette = new int[128];
            for (int ty = y; ty < y + h; ty += 64)
                for (int tx = x; tx < x + w; tx += 64)
                {
                    int tw = Math.Min(64, x + w - tx), th = Math.Min(64, y + h - ty), type = Next(), total = tw * th;
                    void Put(int i, int c) => Frame[(ty + i / tw) * Width + tx + i % tw] = c;
                    int colors = type & 127;
                    if (type == 1) { Box(tx, ty, tw, th, Color()); continue; }
                    if (type == 0) { for (int i = 0; i < total; i++) Put(i, Color()); continue; }
                    if (type > 16 && type < 128 || type == 129) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
                    for (int i = 0; i < colors; i++) palette[i] = Color();
                    if (type < 128)
                    {
                        int bits = colors == 2 ? 1 : colors <= 4 ? 2 : 4;
                        for (int j = 0; j < th; j++)
                            for (int i = 0, b = 0, left = 0; i < tw; i++)
                            {
                                if (left == 0) { b = Next(); left = 8; }
                                left -= bits; int c = b >> left & (1 << bits) - 1;
                                if (c >= colors) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
                                Put(j * tw + i, palette[c]);
                            }
                        continue;
                    }
                    for (int i = 0; i < total;)
                    {
                        int c, n = 1;
                        if (type == 128) { c = Color(); n = Run(); }
                        else
                        {
                            int k = Next();
                            if ((k & 127) >= colors) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
                            c = palette[k & 127]; if (k >= 128) n = Run();
                        }
                        if (n > total - i) throw new InvalidDataException(Tr("VNC verisi bozuk (ZRLE)."));
                        for (; n > 0; n--) Put(i++, c);
                    }
                }
        }

        /// <summary>Hands the inflater one rectangle at a time; "no more data" is not the end of its stream.</summary>
        private sealed class Feeder : Stream
        {
            private byte[] _b = new byte[0]; private int _p;
            public void Set(byte[] b, int start) { _b = b; _p = start; }
            public override int Read(byte[] buffer, int offset, int count) { int n = Math.Min(count, _b.Length - _p); Buffer.BlockCopy(_b, _p, buffer, offset, n); _p += n; return n; }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }

        // ---- To the server ----

        public void RequestUpdate(bool incremental) => TryWrite(new byte[] { 3, (byte)(incremental ? 1 : 0), 0, 0, 0, 0, (byte)(Width >> 8), (byte)Width, (byte)(Height >> 8), (byte)Height });
        public void Pointer(int x, int y, int buttons) => TryWrite(new[] { (byte)5, (byte)buttons, (byte)(x >> 8), (byte)x, (byte)(y >> 8), (byte)y });
        public void Key(uint keysym, bool down) => TryWrite(new byte[] { 4, (byte)(down ? 1 : 0), 0, 0, (byte)(keysym >> 24), (byte)(keysym >> 16), (byte)(keysym >> 8), (byte)keysym });
        public void SendClipboard(string text)
        {
            var b = Encoding.GetEncoding(28591).GetBytes(text.Replace("\r\n", "\n"));
            TryWrite(new byte[] { 6, 0, 0, 0, (byte)(b.Length >> 24), (byte)(b.Length >> 16), (byte)(b.Length >> 8), (byte)b.Length }.Concat(b).ToArray());
        }

        /// <summary>X11 key code of a character.</summary>
        public static uint Keysym(int c) => c switch
        {
            'ş' => 0x1ba, 'Ş' => 0x1aa, 'ğ' => 0x2bb, 'Ğ' => 0x2ab, 'ı' => 0x2b9, 'İ' => 0x2a9, 13 or 10 => 0xff0d, 9 => 0xff09, 8 => 0xff08, 27 => 0xff1b,
            >= 32 and < 256 => (uint)c, _ => 0x01000000u | (uint)c
        };

        private void Write(byte[] b) { lock (_send) _out!.Write(b, 0, b.Length); }
        /// <summary>A broken connection is reported by the reader.</summary>
        private void TryWrite(byte[] b) { if (_disposed) return; try { Write(b); } catch (Exception e) when (e is IOException || e is ObjectDisposedException) { } }

        // ---- From the server ----

        private void Fill(byte[] b, int n) { for (int o = 0; o < n;) { int r = _in.Read(b, o, n - o); if (r <= 0) throw new EndOfStreamException(Tr("Sunucu bağlantıyı kapattı.")); o += r; } }
        private byte[] Bytes(int n) { var b = new byte[n]; Fill(b, n); return b; }
        private int U8() { int b = _in.ReadByte(); return b >= 0 ? b : throw new EndOfStreamException(Tr("Sunucu bağlantıyı kapattı.")); }
        private int U16() => U8() << 8 | U8();
        private uint U32() => (uint)U16() << 16 | (uint)U16();
        private string Text(int n) => Encoding.GetEncoding(28591).GetString(Bytes(n));
        private string Reason() => Text((int)Math.Min(U32(), 4096));
        private void Skip(long n) { var b = new byte[8192]; for (; n > 0; n -= Math.Min(n, b.Length)) Fill(b, (int)Math.Min(n, b.Length)); }

        public void Dispose() { _disposed = true; _tcp.Close(); }
    }
}
