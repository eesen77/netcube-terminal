using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NetcubeTerm.Connections
{
    /// <summary>Plain TCP for testing services. Lines are edited and echoed here and sent with CR LF on Enter.</summary>
    public sealed class RawConnection : ITerminalConnection
    {
        private readonly string _host; private readonly int _port;
        private readonly TcpClient _tcp;
        private readonly LineEditor _line = new();
        private NetworkStream? _stream;
        private volatile bool _disposed;

        public event Action<byte[]>? Data;
        public event Action<string>? Closed;
        public bool Lost { get; private set; }

        public RawConnection(string host, int port)
        {
            _host = host; _port = port;
            _tcp = new TcpClient(AddressFamily.InterNetworkV6) { NoDelay = true };
            _tcp.Client.DualMode = true;
        }

        public void Connect(int cols, int rows)
        {
            if (!_tcp.ConnectAsync(_host, _port).Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException(Tr("Sunucu yanıt vermedi (zaman aşımı)."));
            _tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            _stream = _tcp.GetStream();
            new Thread(ReadLoop) { IsBackground = true, Name = "raw-read" }.Start();
        }

        private void ReadLoop()
        {
            var buf = new byte[32 * 1024]; string reason = Tr("Sunucu bağlantıyı kapattı."); byte last = 0;
            try
            {
                int n;
                while ((n = _stream!.Read(buf, 0, buf.Length)) > 0)
                {
                    // Services often end lines with a bare LF, which a terminal shows as a staircase.
                    using var ms = new MemoryStream(n + 64);
                    for (int i = 0; i < n; i++) { if (buf[i] == 10 && last != 13) ms.WriteByte(13); ms.WriteByte(last = buf[i]); }
                    Data?.Invoke(ms.ToArray());
                }
            }
            catch (Exception e) { reason = e.Message; Lost = true; }
            if (!_disposed) Closed?.Invoke(reason);
        }

        public void Send(byte[] data)
        {
            if (_stream == null) return;
            var send = _line.Feed(data, out var echo);
            if (echo.Length > 0) Data?.Invoke(echo);
            if (send.Length > 0) _stream.Write(send, 0, send.Length);
        }

        public void Resize(int cols, int rows) { }
        public void Dispose() { _disposed = true; _tcp.Close(); }
    }

    /// <summary>Minimal line editing: Enter sends, Backspace deletes, Ctrl+U clears, other control keys go out at once.</summary>
    public sealed class LineEditor
    {
        private readonly StringBuilder _line = new();
        private readonly Decoder _utf8 = Encoding.UTF8.GetDecoder();

        public byte[] Feed(byte[] data, out byte[] echo)
        {
            var chars = new char[data.Length + 2];
            int n = _utf8.GetChars(data, 0, data.Length, chars, 0);
            var send = new StringBuilder(); var show = new StringBuilder();
            void Back() { int k = _line.Length > 1 && char.IsLowSurrogate(_line[_line.Length - 1]) ? 2 : 1; _line.Length -= k; show.Append(k == 2 ? "\b\b  \b\b" : "\b \b"); }
            for (int i = 0; i < n; i++)
            {
                char c = chars[i];
                if (c == '\r') { send.Append(_line).Append("\r\n"); _line.Clear(); show.Append("\r\n"); }
                else if (c == '\b' || c == 127) { if (_line.Length > 0) Back(); }
                else if (c == 21) while (_line.Length > 0) Back();
                else if (c == 27) break; // arrow and function keys
                else if (c < 32 && c != '\t') send.Append(c);
                else { _line.Append(c); show.Append(c); }
            }
            echo = Encoding.UTF8.GetBytes(show.ToString());
            return Encoding.UTF8.GetBytes(send.ToString());
        }
    }
}
