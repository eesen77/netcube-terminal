using System;
using System.IO;
using System.Text;

namespace NetcubeTerm.Core
{
    /// <summary>Readable, unencrypted log of a terminal: each line as it looked when it was finished, without colours and corrected typing.</summary>
    public sealed class PlainLog : IDisposable
    {
        private const int MaxLine = 64 * 1024;
        private readonly object _lock = new();
        private readonly StreamWriter _file;
        private readonly bool _stamps;
        private readonly Decoder _utf8 = Encoding.UTF8.GetDecoder();
        private readonly StringBuilder _line = new();
        private DateTime _started;
        private bool _closed;

        public string Path { get; }
        /// <summary>Raised once when writing fails; the log is closed then.</summary>
        public event Action<string>? Failed;

        public PlainLog(string path, bool append, bool stamps)
        {
            var dir = System.IO.Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            Path = path; _stamps = stamps;
            _file = new StreamWriter(new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
        }

        public void Write(byte[] data)
        {
            string? error = null;
            lock (_lock)
            {
                if (_closed) return;
                try
                {
                    var chars = new char[data.Length + 2]; int n = _utf8.GetChars(data, 0, data.Length, chars, 0);
                    for (int i = 0; i < n; i++)
                    {
                        if (_line.Length == 0) _started = DateTime.Now;
                        if (chars[i] == '\n' || _line.Length >= MaxLine) Finish();
                        if (chars[i] != '\n') _line.Append(chars[i]);
                    }
                    _file.Flush();
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { _closed = true; try { _file.Dispose(); } catch (IOException) { } error = e.Message; }
            }
            if (error != null) Failed?.Invoke(error);
        }

        private void Finish()
        {
            var text = Connections.ConfigReader.Render(_line.ToString())[0]; _line.Clear();
            _file.Write(_stamps ? $"[{_started:yyyy-MM-dd HH:mm:ss}] {text}\r\n" : text + "\r\n");
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_closed) return;
                _closed = true;
                try { if (_line.Length > 0) Finish(); _file.Dispose(); } catch (IOException) { }
            }
        }

        /// <summary>"folder\name-20261230-181500.log"; never an existing file.</summary>
        public static string AutomaticPath(string folder, string name, DateTime now)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var start = System.IO.Path.Combine(folder, $"{name.Trim().TrimEnd('.')}-{now:yyyyMMdd-HHmmss}"); var path = start + ".log";
            for (int i = 2; File.Exists(path); i++) path = $"{start}-{i}.log";
            return path;
        }
    }
}
