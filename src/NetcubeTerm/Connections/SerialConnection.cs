using System;
using System.IO.Ports;
using System.Threading;
using NetcubeTerm.Core;

namespace NetcubeTerm.Connections
{
    public sealed class SerialConnection : ITerminalConnection
    {
        private readonly SerialPort _port;
        private volatile bool _disposed;

        public event Action<byte[]>? Data;
        public event Action<string>? Closed;
        public bool Lost => false;

        public SerialConnection(Session s)
        {
            _port = new SerialPort(s.SerialPort, s.BaudRate, Parse<Parity>(s.Parity), s.DataBits, Parse<StopBits>(s.StopBits))
            { Handshake = Parse<Handshake>(s.FlowControl), WriteTimeout = 3000, DtrEnable = true };
            // RTS is driven by the driver when hardware flow control is on.
            if (_port.Handshake == Handshake.None || _port.Handshake == Handshake.XOnXOff) _port.RtsEnable = true;
        }

        private static T Parse<T>(string v) where T : struct => Enum.TryParse<T>(v, out var r) ? r : default;

        public void Connect(int cols, int rows)
        {
            _port.Open();
            new Thread(ReadLoop) { IsBackground = true, Name = "serial-read" }.Start();
        }

        private void ReadLoop()
        {
            var buf = new byte[4096];
            string reason = Tr("Seri port kapandı.");
            try
            {
                var stream = _port.BaseStream;
                while (!_disposed)
                {
                    int n = stream.Read(buf, 0, buf.Length);
                    if (n <= 0) continue;
                    var d = new byte[n];
                    Buffer.BlockCopy(buf, 0, d, 0, n);
                    Data?.Invoke(d);
                }
            }
            catch (Exception e) { reason = e.Message; }
            if (!_disposed) Closed?.Invoke(reason);
        }

        public void Send(byte[] data) { if (_port.IsOpen) _port.Write(data, 0, data.Length); }
        /// <summary>Holds the line in the break state, as network gear expects for password recovery.</summary>
        public void SendBreak()
        {
            _port.BreakState = true;
            System.Threading.Tasks.Task.Delay(400).ContinueWith(_ => { try { _port.BreakState = false; } catch (Exception) { /* closed meanwhile */ } });
        }

        /// <summary>Ports that automatic selection may use. Bluetooth ones are virtual and always present, so they never count.</summary>
        public static System.Collections.Generic.List<(string port, string device)> Candidates(System.Collections.Generic.List<(string port, string device)> ports) =>
            ports.FindAll(p => p.device.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) < 0);

        /// <summary>Port names with the device behind them, such as "USB Serial Port".</summary>
        public static System.Collections.Generic.List<(string port, string device)> Ports()
        {
            var names = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var q = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");
                foreach (var o in q.Get())
                {
                    var m = System.Text.RegularExpressions.Regex.Match(o["Name"] as string ?? "", @"^(.*)\((COM\d+)\)");
                    if (m.Success) names[m.Groups[2].Value] = m.Groups[1].Value.Trim();
                }
            }
            catch (Exception e) when (e is System.Management.ManagementException || e is System.Runtime.InteropServices.COMException || e is UnauthorizedAccessException) { }
            var list = new System.Collections.Generic.List<(string port, string device)>();
            foreach (var p in SerialPort.GetPortNames()) list.Add((p, names.TryGetValue(p, out var d) ? d : ""));
            list.Sort((a, b) => a.port.Length != b.port.Length ? a.port.Length - b.port.Length : string.CompareOrdinal(a.port, b.port));
            return list;
        }

        public void Resize(int cols, int rows) { }
        public void Dispose() { _disposed = true; try { _port.Dispose(); } catch (Exception) { /* device was unplugged */ } }
    }
}
