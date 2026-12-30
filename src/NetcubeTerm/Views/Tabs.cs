using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using Renci.SshNet.Common;

namespace NetcubeTerm.Views
{
    public enum TabState { Idle, Connecting, Connected, Closed }

    /// <summary>Content of one tab. It stays in the visual tree while hidden, so sessions keep running.</summary>
    public abstract class TabView : UserControl, IDisposable, INotifyPropertyChanged
    {
        private TabState _state;
        private string _title = "";
        public string Title { get => _title; protected set { if (_title == value) return; _title = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title))); } }
        public string Glyph { get; protected set; } = "";
        public Session? Session { get; protected set; }
        public event PropertyChangedEventHandler? PropertyChanged;
        public event Action? StateChanged;

        public TabState State
        {
            get => _state;
            protected set { _state = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StateBrush))); StateChanged?.Invoke(); }
        }
        public virtual string? CloseWarning => _state == TabState.Connected ? TrF($"\"{Title}\" bağlantısı kapatılsın mı?") : null;
        public Brush StateBrush => _state switch
        {
            TabState.Connected => Ui.Brush("Ok"), TabState.Connecting => Ui.Brush("Warn"), TabState.Closed => Ui.Brush("Danger"), _ => Brushes.Transparent
        };
        public virtual void ThemeChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StateBrush)));
        public virtual void Activated() { }
        public virtual void SetFontSize(int px) { }
        /// <summary>Font family or history length changed in the vault.</summary>
        public virtual void SetFont() { }
        public abstract void Dispose();
    }

    public sealed class TerminalTab : TabView
    {
        private readonly TerminalView _view = new();
        private ITerminalConnection? _connection;
        private SessionLogWriter? _log;
        private volatile PlainLog? _plain;
        private readonly Login _login = new();
        private readonly Route _route = new();
        private TelnetLogin? _auto;
        private readonly Reconnect _again = new();
        private System.Threading.CancellationTokenSource? _waiting;
        private bool _disposed;

        public TerminalTab(Session s, Action<int> zoom)
        {
            Session = s; Title = s.DisplayName; Glyph = Ui.Glyph(s.Protocol);
            Content = _view;
            _view.Ready += () => _ = ConnectAsync();
            _view.Input += OnInput;
            _view.Zoom += zoom;
            _view.SaveRequested += () => _ = SaveTextAsync();
            _view.Break += () => TrySend(c => { if (c is SerialConnection s1) s1.SendBreak(); else if (c is TelnetConnection t) t.SendBreak(); });
            _view.Resized += (c, r) => { _log?.Resize(c, r); TrySend(x => x.Resize(c, r)); };
        }

        private async Task<ITerminalConnection> CreateAsync(Session s)
        {
            void Info(string text) => Notice(text, 90);
            switch (s.Protocol)
            {
                case Protocol.Serial: return new SerialConnection(s);
                case Protocol.Shell: return new ShellConnection(s.Command);
                case Protocol.Telnet: { var at = await _route.OpenAsync(s, Info); { var c = App.Vault.Data.Resolve(s); _auto = c.Password.Length > 0 ? new TelnetLogin(c.Username, c.Password) : null; } return new TelnetConnection(at.Host, at.Port); }
                case Protocol.Raw: { var at = await _route.OpenAsync(s, Info); return new RawConnection(at.Host, at.Port); }
                default: return new SshConnection(s, await _route.ConnectAsync(s, _login, i => new Renci.SshNet.SshClient(i), Info), Info);
            }
        }

        internal static string? KnownHost(string id) => App.Vault.Data.KnownHosts.TryGetValue(id, out var f) ? f : null;

        private async Task ConnectAsync()
        {
            if (State == TabState.Connecting || State == TabState.Connected || _disposed) return;
            _waiting?.Cancel(); _waiting = null;
            State = TabState.Connecting;
            ITerminalConnection? conn = null;
            try
            {
                var s = Session!;
                if (s.Protocol == Protocol.Serial && s.SerialPort == Session.AutoPort)
                {
                    var port = await FindPortAsync();
                    if (_disposed) return;
                    if (port == null) return;
                    s = s.Clone(); s.SerialPort = port;
                }
                Notice(s.Protocol == Protocol.Shell ? TrF($"{s.Command} başlatılıyor…") : TrF($"{s.Endpoint} adresine bağlanılıyor…"), 90);
                _auto = null;
                conn = await CreateAsync(s);
                if (_disposed) { conn.Dispose(); return; }
                _connection = conn;
                var current = conn;
                bool first = true;
                conn.Data += d =>
                {
                    // Opened on first output, so failed attempts leave no empty logs.
                    if (first) { first = false; if (_connection == current) StartLog(s); }
                    _log?.Output(d); _plain?.Write(d); _view.Write(d);
                    if (_auto is { Done: false } auto && auto.Feed(System.Text.Encoding.UTF8.GetString(d)) is { } answer) current.Send(answer);
                };
                conn.Closed += r => Dispatcher.BeginInvoke(new Action(() => { if (_connection == current) Ended(_route.Error ?? r, _again.Wanted(current.Lost)); }));
                await Task.Run(() => current.Connect(_view.Cols, _view.Rows));
                if (_disposed) { conn.Dispose(); return; }
                if (_connection != conn) return; // the remote side already closed it
                State = TabState.Connected; _again.Connected();
                // The window may have been resized while connecting.
                TrySend(x => x.Resize(_view.Cols, _view.Rows));
            }
            catch (Exception e)
            {
                if (_disposed) return;
                // Refused logins are not repeated: that could lock the account.
                Ended(_route.Error ?? SshSupport.Describe(e), _again.Trying && !(ConfigJob.Refused(e) || e is OperationCanceledException));
            }
        }

        /// <summary>The port Windows reports now; asks when there are several, null when none was chosen.</summary>
        private async Task<string?> FindPortAsync()
        {
            var ports = SerialConnection.Candidates(await Task.Run(SerialConnection.Ports));
            if (_disposed) return null;
            if (ports.Count == 1) return ports[0].port;
            if (ports.Count == 0)
            { Ended(Tr("Seri port bulunamadı. Konsol kablosunu takın; Bluetooth portu kullanacaksanız oturum ayarından seçin.")); return null; }
            var list = string.Join("\n", ports.ConvertAll(p => $"{p.port}  –  {p.device}"));
            var answer = Ui.Prompt(Title, Tr("Birden çok seri port var. Hangisi kullanılsın?\n\n") + list, ports[0].port)?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(answer)) { Ended(Tr("Port seçilmedi.")); return null; }
            return answer;
        }

        private void StartLog(Session s)
        {
            if (s.PlainLog && _plain == null)
                try { StartPlain(PlainLog.AutomaticPath(App.PlainLogDir, Title, DateTime.Now), false, App.Vault.Data.PlainLogStamps); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { Notice(Tr("Günlük dosyası açılamadı: ") + e.Message, 31); }
            if (!s.LogEnabled) return;
            try
            {
                _log = new SessionLogWriter(App.Vault, App.LogDir, Title, s.Endpoint);
                _log.Failed += m => Notice(Tr("Oturum kaydı durdu: ") + m, 31);
                _log.Resize(_view.Cols, _view.Rows);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            { Notice(Tr("Oturum kaydı başlatılamadı: ") + e.Message, 31); }
        }

        /// <summary>File the output is being written to in readable form, or null.</summary>
        public string? PlainPath => _plain?.Path;

        private void StartPlain(string path, bool append, bool stamps)
        {
            var log = new PlainLog(path, append, stamps);
            log.Failed += m => { if (_plain == log) _plain = null; Notice(Tr("Günlük dosyası durdu: ") + m, 31); };
            _plain = log; Notice(TrF($"Çıktı bu dosyaya da yazılıyor (şifresiz): {path}"), 90);
        }

        public void StopPlain() { var p = _plain; _plain = null; if (p == null) return; p.Dispose(); Notice(TrF($"Günlük dosyası kapatıldı: {p.Path}"), 90); }

        /// <summary>Asks for a file and writes everything that arrives from now on into it.</summary>
        public void AskPlain()
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = Tr("Günlük dosyası (şifresiz)"), Filter = Tr("Günlük dosyası|*.log;*.txt|Tüm dosyalar|*.*"), FileName = Path.GetFileName(PlainLog.AutomaticPath("", Title, DateTime.Now)), OverwritePrompt = false };
            if (Directory.Exists(App.PlainLogDir)) d.InitialDirectory = App.PlainLogDir;
            if (d.ShowDialog() != true) return;
            int how = File.Exists(d.FileName) ? Ui.Choose(Tr("Günlük dosyası"), Tr("Bu dosya zaten var."), Tr("Sonuna ekle"), Tr("Üzerine yaz")) : 1;
            if (how < 0) return;
            try { _plain?.Dispose(); _plain = null; StartPlain(d.FileName, how == 0, App.Vault.Data.PlainLogStamps); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(Tr("Günlük dosyası açılamadı: ") + e.Message); }
        }

        /// <summary>Saves what the terminal shows, with its history, as a text file.</summary>
        public async Task SaveTextAsync()
        {
            if (await _view.GetTextAsync() is not { } text) { Ui.Error(Tr("Terminal metni alınamadı.")); return; }
            if (text.Length == 0) { Ui.Info(Tr("Terminalde kaydedilecek metin yok.")); return; }
            var d = new Microsoft.Win32.SaveFileDialog { Title = Tr("Terminal metnini kaydet"), Filter = Tr("Metin dosyası|*.txt"), FileName = SftpTab.SafeName($"{Title}-{DateTime.Now:yyyyMMdd-HHmm}.txt") };
            if (d.ShowDialog() != true) return;
            try { File.WriteAllText(d.FileName, text, new System.Text.UTF8Encoding(true)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(e.Message); }
        }

        private void StopLog() { _log?.Dispose(); _log = null; }

        private void Ended(string reason, bool again = false)
        {
            if (_disposed) return;
            var c = _connection; _connection = null;
            // Disposing an SSH client can wait on the network.
            if (c != null) Task.Run(() => c.Dispose());
            StopLog();
            State = TabState.Closed;
            if (again && App.Vault.Data.AutoReconnect && Session!.Protocol != Protocol.Serial && Session.Protocol != Protocol.Shell && _again.Next() is { } delay) _ = WaitAsync(reason, delay);
            else { _again.Stop(); Notice(reason + Tr("  Yeniden bağlanmak için Enter'a basın."), 33); }
        }

        private async Task WaitAsync(string reason, TimeSpan delay)
        {
            var stop = _waiting = new System.Threading.CancellationTokenSource();
            Notice(reason + TrF($"  {(int)delay.TotalSeconds} sn sonra yeniden denenecek. Hemen: Enter, vazgeç: Esc."), 33);
            try { await Task.Delay(delay, stop.Token); } catch (OperationCanceledException) { return; }
            if (!_disposed) await ConnectAsync();
        }

        private void Notice(string text, int color) => _view.Write($"\r\n\x1b[0m\x1b[{color}m[{Brand.Name}] {text}\x1b[0m\r\n");

        /// <summary>Raised for typed input only, so MultiExec can repeat it elsewhere.</summary>
        public event Action<TerminalTab, byte[]>? Typed;
        public void SendInput(byte[] data) => TrySend(c => c.Send(data));

        private void OnInput(byte[] data, bool typed)
        {
            if (State == TabState.Connected) { if (typed) _again.Typed(data); SendInput(data); if (typed) _auto = null; if (typed) Typed?.Invoke(this, data); }
            else if (State == TabState.Closed && data.Length == 1 && data[0] == 13) _ = ConnectAsync();
            else if (_waiting != null && data.Length == 1 && data[0] == 27) { _waiting.Cancel(); _waiting = null; _again.Stop(); Notice(Tr("Yeniden bağlanmaktan vazgeçildi. Bağlanmak için Enter'a basın."), 33); }
        }

        private void TrySend(Action<ITerminalConnection> action)
        {
            var c = _connection;
            if (c == null || State != TabState.Connected) return;
            try { action(c); } catch (Exception e) { Ended(SshSupport.Describe(e)); }
        }

        public override void Activated() => _view.FocusTerminal();
        public override void SetFontSize(int px) => _view.SetFontSize(px);
        public override void SetFont() => _view.SetFont();

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _waiting?.Cancel();
            var plain = _plain; _plain = null; plain?.Dispose();
            _view.Dispose(); // first: releases a reader blocked in Write
            var c = _connection; _connection = null;
            if (c != null) Task.Run(() => c.Dispose());
            _route.Dispose();
            StopLog();
        }
    }

    public sealed class LogViewTab : TabView
    {
        private readonly TerminalView _view = new(true);
        private volatile bool _disposed;

        public LogViewTab(LogInfo log, Action<int> zoom)
        {
            Title = $"{log.Name} · {log.Started:dd.MM HH:mm}"; Glyph = "\uE81C";
            Content = _view;
            _view.Zoom += zoom;
            _view.Ready += () => Task.Run(() =>
            {
                bool complete = false;
                try
                {
                    foreach (var r in SessionLogReader.Read(App.Vault, log.Path))
                    {
                        if (_disposed) return;
                        if (r.Type == LogRecordType.Output) _view.Write(r.Data);
                        else if (r.Type == LogRecordType.Resize) _view.SetSize(BitConverter.ToInt32(r.Data, 0), BitConverter.ToInt32(r.Data, 4));
                        else if (r.Type == LogRecordType.End) complete = true;
                    }
                }
                catch (IOException e) { _view.Write($"\r\n\x1b[31m{e.Message}\x1b[0m\r\n"); }
                _view.Write(complete ? Tr("\r\n\x1b[0m\x1b[90m── kayıt sonu ──\x1b[0m\r\n")
                    : Tr("\r\n\x1b[0m\x1b[33m── kayıt burada kesiliyor: oturum hâlâ açık, uygulama beklenmedik kapanmış ya da dosya değiştirilmiş ──\x1b[0m\r\n"));
            });
        }

        public override void Activated() => _view.FocusTerminal();
        public override void SetFontSize(int px) => _view.SetFontSize(px);
        public override void Dispose() { _disposed = true; _view.Dispose(); }
    }
}
