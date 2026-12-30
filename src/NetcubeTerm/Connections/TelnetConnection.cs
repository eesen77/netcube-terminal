using System;
using System.Net.Sockets;
using System.Threading;

namespace NetcubeTerm.Connections
{
    public sealed class TelnetConnection : ITerminalConnection
    {
        private readonly string _host; private readonly int _port;
        private readonly object _lock = new();
        private readonly TcpClient _tcp;
        private NetworkStream? _stream;
        private TelnetParser? _parser;
        private volatile bool _disposed;

        public event Action<byte[]>? Data;
        public event Action<string>? Closed;
        public bool Lost { get; private set; }

        public TelnetConnection(string host, int port)
        {
            _host = host; _port = port;
            _tcp = new TcpClient(AddressFamily.InterNetworkV6) { NoDelay = true };
            _tcp.Client.DualMode = true;
        }

        public void Connect(int cols, int rows)
        {
            if (!_tcp.ConnectAsync(_host, _port).Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException(Tr("Sunucu yanıt vermedi (zaman aşımı)."));
            _tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            _parser = new TelnetParser(cols, rows);
            _stream = _tcp.GetStream();
            new Thread(ReadLoop) { IsBackground = true, Name = "telnet-read" }.Start();
        }

        private void ReadLoop()
        {
            var buf = new byte[32 * 1024];
            string reason = Tr("Sunucu bağlantıyı kapattı.");
            try
            {
                int n;
                while ((n = _stream!.Read(buf, 0, buf.Length)) > 0)
                {
                    byte[] data;
                    lock (_lock)
                    {
                        data = _parser!.Feed(buf, n, out var reply);
                        if (reply.Length > 0) _stream.Write(reply, 0, reply.Length);
                    }
                    if (data.Length > 0) Data?.Invoke(data);
                }
            }
            catch (Exception e) { reason = e.Message; Lost = true; }
            if (!_disposed) Closed?.Invoke(reason);
        }

        public void Send(byte[] data)
        {
            lock (_lock) { if (_stream == null) return; var b = _parser!.Encode(data); _stream.Write(b, 0, b.Length); }
        }

        public void SendBreak() { lock (_lock) _stream?.Write(new byte[] { 255, 243 }, 0, 2); }

        public void Resize(int cols, int rows)
        {
            lock (_lock) { if (_stream == null) return; var b = _parser!.Resize(cols, rows); if (b.Length > 0) _stream.Write(b, 0, b.Length); }
        }

        public void Dispose() { _disposed = true; _tcp.Close(); }
    }
}
