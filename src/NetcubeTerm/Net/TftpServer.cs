using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NetcubeTerm.Net
{
    /// <summary>TFTP (RFC 1350) with blksize, timeout and tsize options (RFC 2347-2349), for device configs and firmware.</summary>
    public sealed class TftpServer : IDisposable
    {
        private const int MaxTransfers = 32;
        private readonly FileRoot _root; private readonly bool _allowWrite; private readonly Action<string> _log;
        private readonly UdpClient _udp;
        private readonly HashSet<string> _active = new();
        private volatile bool _stopped;

        public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint).Port;

        public TftpServer(string root, IPAddress bind, int port, bool allowWrite, Action<string> log)
        {
            _root = new FileRoot(root); _allowWrite = allowWrite; _log = log;
            _udp = new UdpClient(new IPEndPoint(bind, port));
            _udp.Client.IOControl(-1744830452 /* SIO_UDP_CONNRESET */, new byte[4], null); // a vanished client must not break Receive
            new Thread(Listen) { IsBackground = true, Name = "tftp" }.Start();
        }

        private void Listen()
        {
            while (!_stopped)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                byte[] packet;
                try { packet = _udp.Receive(ref from); }
                catch (Exception) when (_stopped) { return; }
                catch (SocketException) { continue; }
                if (packet.Length < 4 || packet[0] != 0 || packet[1] != 1 && packet[1] != 2) continue;
                var key = from.ToString();
                // Clients repeat a request when the first answer is slow.
                lock (_active) { if (_active.Count >= MaxTransfers || !_active.Add(key)) continue; }
                new Thread(() => { try { Handle(packet, from); } finally { lock (_active) _active.Remove(key); } }) { IsBackground = true, Name = "tftp-transfer" }.Start();
            }
        }

        private void Handle(byte[] request, IPEndPoint client)
        {
            var f = Encoding.UTF8.GetString(request, 2, request.Length - 2).Split('\0');
            bool write = request[1] == 2;
            var name = f[0];
            var local = ((IPEndPoint)_udp.Client.LocalEndPoint).Address;
            using var s = new UdpClient(new IPEndPoint(local, 0));
            s.Client.IOControl(-1744830452, new byte[4], null);
            s.Connect(client);
            try
            {
                var path = _root.Resolve("/", name);
                if (path == null || write && !_allowWrite) { Error(s, 2, "Access denied"); _log(TrF($"TFTP {client.Address}: reddedildi – {name}")); return; }
                if (!write && !File.Exists(path)) { Error(s, 1, "File not found"); _log(TrF($"TFTP {client.Address}: dosya yok – {name}")); return; }
                int block = 512, timeout = 3; long size = write ? -1 : new FileInfo(path).Length;
                var oack = new MemoryStream(); oack.Write(new byte[] { 0, 6 }, 0, 2);
                for (int i = 2; i + 1 < f.Length; i += 2)
                {
                    if (!long.TryParse(f[i + 1], out var v)) continue;
                    var opt = f[i].ToLowerInvariant();
                    if (opt == "blksize" && v >= 8) v = block = (int)Math.Min(v, 8192);
                    else if (opt == "timeout" && v >= 1 && v <= 255) timeout = (int)Math.Min(v, 30);
                    else if (opt == "tsize") { if (write) size = v; else v = size; }
                    else continue;
                    var b = Encoding.ASCII.GetBytes(opt + "\0" + v + "\0"); oack.Write(b, 0, b.Length);
                }
                s.Client.ReceiveTimeout = timeout * 1000;
                var first = oack.Length > 2 ? oack.ToArray() : null;
                _log($"TFTP {client.Address}: {(write ? Tr("alınıyor") : Tr("gönderiliyor"))} – {name}");
                long total = write ? ReceiveFile(s, path, block, first) : SendFile(s, path, block, first);
                _log(TrF($"TFTP {client.Address}: tamamlandı – {name} ({Core.LogInfo.FormatSize(total)})"));
            }
            catch (Exception e)
            {
                _log(TrF($"TFTP {client.Address}: başarısız – {name}: {e.Message}"));
                try { Error(s, 0, "Transfer failed"); } catch (Exception) { }
            }
        }

        private long SendFile(UdpClient s, string path, int block, byte[]? oack)
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (oack != null) Exchange(s, oack, 4, 0);
            var data = new byte[block + 4]; long total = 0; ushort n = 1;
            for (; ; n++) // wraps to 0 past 65535, as clients expect for large files
            {
                int len = 0, r;
                while (len < block && (r = file.Read(data, 4 + len, block - len)) > 0) len += r;
                data[0] = 0; data[1] = 3; data[2] = (byte)(n >> 8); data[3] = (byte)n;
                var packet = new byte[len + 4]; Buffer.BlockCopy(data, 0, packet, 0, packet.Length);
                Exchange(s, packet, 4, n);
                total += len;
                if (len < block) return total;
            }
        }

        private long ReceiveFile(UdpClient s, string path, int block, byte[]? oack)
        {
            long total = 0; byte[] last = null!;
            FileRoot.Receive(path, file =>
            {
                last = oack ?? new byte[] { 0, 4, 0, 0 };
                for (ushort n = 1; ; n++)
                {
                    var d = Exchange(s, last, 3, n);
                    file.Write(d, 4, d.Length - 4); total += d.Length - 4;
                    last = new byte[] { 0, 4, (byte)(n >> 8), (byte)n };
                    if (d.Length - 4 < block) break;
                }
            });
            s.Send(last, last.Length); // only after the file is safely in place
            return total;
        }

        /// <summary>Sends a packet, resending on timeout, until the expected opcode and block arrive.</summary>
        private byte[] Exchange(UdpClient s, byte[] packet, byte opcode, ushort block)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (_stopped) throw new IOException(Tr("Sunucu durduruldu."));
                s.Send(packet, packet.Length);
                var limit = DateTime.UtcNow.AddMilliseconds(s.Client.ReceiveTimeout);
                try
                {
                    while (DateTime.UtcNow < limit)
                    {
                        IPEndPoint? from = null;
                        var r = s.Receive(ref from);
                        if (r.Length < 4) continue;
                        if (r[1] == 5) throw new IOException(Tr("Karşı taraf iptal etti: ") + Encoding.UTF8.GetString(r, 4, r.Length - 4).TrimEnd('\0'));
                        if (r[1] == opcode && (r[2] << 8 | r[3]) == block) return r; // older duplicates are ignored
                    }
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { }
            }
            throw new IOException(Tr("zaman aşımı"));
        }

        private static void Error(UdpClient s, byte code, string text)
        {
            var b = Encoding.ASCII.GetBytes("\0\x05\0" + (char)code + text + "\0");
            s.Send(b, b.Length);
        }

        public void Dispose() { _stopped = true; _udp.Close(); }
    }
}
