using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NetcubeTerm.Connections
{
    /// <summary>Telnet option negotiation (RFC 854/1073/1091), independent of the socket. Not thread-safe.</summary>
    public sealed class TelnetParser
    {
        private const byte IAC = 255, DONT = 254, DO = 253, WONT = 252, WILL = 251, SB = 250, SE = 240;
        private const byte OptBinary = 0, OptEcho = 1, OptSga = 3, OptTtype = 24, OptNaws = 31;
        private enum State { Data, Iac, Option, Sub, SubIac }

        private State _state;
        private byte _command;
        private readonly List<byte> _sub = new();
        private readonly Dictionary<byte, bool> _local = new(), _remote = new();
        private int _cols, _rows;

        public TelnetParser(int cols, int rows) { _cols = cols; _rows = rows; }

        /// <summary>Returns terminal data; anything that must be sent back is in <paramref name="reply"/>.</summary>
        public byte[] Feed(byte[] input, int count, out byte[] reply)
        {
            var data = new MemoryStream(count);
            var answer = new MemoryStream();
            for (int i = 0; i < count; i++)
            {
                byte b = input[i];
                switch (_state)
                {
                    case State.Data:
                        if (b == IAC) _state = State.Iac; else data.WriteByte(b);
                        break;
                    case State.Iac:
                        if (b == IAC) { data.WriteByte(IAC); _state = State.Data; }
                        else if (b == SB) { _sub.Clear(); _state = State.Sub; }
                        else if (b >= WILL && b <= DONT) { _command = b; _state = State.Option; }
                        else _state = State.Data;
                        break;
                    case State.Option:
                        Negotiate(_command, b, answer);
                        _state = State.Data;
                        break;
                    case State.Sub:
                        if (b == IAC) _state = State.SubIac;
                        else if (_sub.Count < 1024) _sub.Add(b);
                        break;
                    case State.SubIac:
                        if (b == SE) { Subnegotiation(answer); _state = State.Data; }
                        else { if (b == IAC && _sub.Count < 1024) _sub.Add(b); _state = State.Sub; }
                        break;
                }
            }
            reply = answer.ToArray();
            return data.ToArray();
        }

        private void Negotiate(byte cmd, byte opt, Stream reply)
        {
            // Reply only when the state changes, otherwise two sides can loop forever.
            if (cmd == DO || cmd == DONT)
            {
                bool want = cmd == DO, ok = want && (opt == OptTtype || opt == OptNaws || opt == OptSga || opt == OptBinary);
                _local.TryGetValue(opt, out var now);
                if (now == ok && (ok || !want)) return;
                _local[opt] = ok;
                Write(reply, IAC, ok ? WILL : WONT, opt);
                if (ok && opt == OptNaws) WriteNaws(reply);
            }
            else
            {
                bool want = cmd == WILL, ok = want && (opt == OptEcho || opt == OptSga || opt == OptBinary);
                _remote.TryGetValue(opt, out var now);
                if (now == ok && (ok || !want)) return;
                _remote[opt] = ok;
                Write(reply, IAC, ok ? DO : DONT, opt);
            }
        }

        private void Subnegotiation(Stream reply)
        {
            if (_sub.Count >= 2 && _sub[0] == OptTtype && _sub[1] == 1)
            {
                Write(reply, IAC, SB, OptTtype, 0);
                Write(reply, Encoding.ASCII.GetBytes("XTERM-256COLOR"));
                Write(reply, IAC, SE);
            }
        }

        /// <summary>Returns the window size message to send, empty if the server did not ask for it.</summary>
        public byte[] Resize(int cols, int rows)
        {
            _cols = cols; _rows = rows;
            var ms = new MemoryStream();
            if (_local.TryGetValue(OptNaws, out var on) && on) WriteNaws(ms);
            return ms.ToArray();
        }

        private void WriteNaws(Stream s)
        {
            Write(s, IAC, SB, OptNaws);
            foreach (var b in new[] { (byte)(_cols >> 8), (byte)_cols, (byte)(_rows >> 8), (byte)_rows })
            { s.WriteByte(b); if (b == IAC) s.WriteByte(IAC); }
            Write(s, IAC, SE);
        }

        /// <summary>Escapes 0xFF, and sends a bare CR as CR NUL unless in binary mode.</summary>
        public byte[] Encode(byte[] data)
        {
            var ms = new MemoryStream(data.Length + 4);
            bool binary = _local.TryGetValue(OptBinary, out var on) && on;
            for (int i = 0; i < data.Length; i++)
            {
                ms.WriteByte(data[i]);
                if (data[i] == IAC) ms.WriteByte(IAC);
                else if (data[i] == 13 && !binary && (i + 1 >= data.Length || data[i + 1] != 10)) ms.WriteByte(0);
            }
            return ms.ToArray();
        }

        private static void Write(Stream s, params byte[] b) => s.Write(b, 0, b.Length);
    }
}
