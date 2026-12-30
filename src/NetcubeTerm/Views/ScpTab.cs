using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using Renci.SshNet;
using Session = NetcubeTerm.Core.Session;

namespace NetcubeTerm.Views
{
    /// <summary>File copy for devices without SFTP. SCP cannot list folders, so the remote path is typed.</summary>
    public sealed class ScpTab : TabView
    {
        private readonly Login _login = new();
        private readonly Route _route = new();
        private readonly TextBox _path = new() { Tag = Tr("Örnek: flash:startup.cfg ya da /tmp/dosya.txt"), Margin = new Thickness(0, 6, 0, 12) };
        private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
        private readonly StackPanel _form = new() { Width = 520, Margin = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Button _cancel = new() { Content = Tr("İptal"), Visibility = Visibility.Collapsed };
        private ScpClient? _client;
        private bool _disposed, _busy, _cancelled;
        private DateTime _last;

        public ScpTab(Session s)
        {
            Session = s; Title = "SCP · " + s.DisplayName; Glyph = Ui.Glyph(Protocol.Scp);
            _form.Children.Add(new TextBlock { Text = Tr("Cihazdaki dosya yolu") });
            System.Windows.Automation.AutomationProperties.SetName(_path, Tr("Cihazdaki dosya yolu"));
            _form.Children.Add(_path);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(Button b, Action act) { b.Margin = new Thickness(0, 0, 8, 0); b.Click += (_, _) => act(); row.Children.Add(b); }
            Add(new Button { Content = Tr("Cihazdan indir…") }, Download);
            Add(new Button { Content = Tr("Cihaza gönder…") }, Upload);
            Add(_cancel, () => _cancelled = true);
            _form.Children.Add(row); _form.Children.Add(_status);
            Status(Tr("SCP klasör listelemez; dosyanın tam yolunu yazın. Cihaz SFTP destekliyorsa SFTP daha kullanışlıdır."));
            Content = _form;
        }

        private void Status(string text, bool error = false) { _status.Text = text; _status.Paint(TextBlock.ForegroundProperty, error ? "Danger" : "Muted"); }

        /// <summary>Joins a file name to a remote folder; a path that names a file is kept.</summary>
        public static string Target(string remote, string file) => remote.Length == 0 || remote.EndsWith("/") || remote.EndsWith(":") ? remote + file : remote;

        private void Download()
        {
            var remote = _path.Text.Trim();
            if (remote.Length == 0) { Status(Tr("Önce cihazdaki dosya yolunu yazın."), true); return; }
            var d = new Microsoft.Win32.SaveFileDialog { FileName = SftpTab.SafeName(Regex.Match(remote, @"[^/\\:]*$").Value), Filter = Tr("Tüm dosyalar|*.*") };
            if (d.ShowDialog() != true) return;
            Run(Tr("İndirildi: ") + d.FileName, c =>
            {
                var part = d.FileName + ".part";
                try
                {
                    using (var f = File.Create(part)) c.Download(remote, f);
                    if (File.Exists(d.FileName)) File.Delete(d.FileName);
                    File.Move(part, d.FileName);
                }
                finally { File.Delete(part); }
            });
        }

        private void Upload()
        {
            var d = new Microsoft.Win32.OpenFileDialog();
            if (d.ShowDialog() != true) return;
            var remote = Target(_path.Text.Trim(), Path.GetFileName(d.FileName));
            if (!Ui.Confirm(TrF($"{Path.GetFileName(d.FileName)} cihaza gönderilsin mi?\n\nHedef: {remote}\n\nAynı adlı dosya varsa üzerine yazılır."))) return;
            Run(Tr("Gönderildi: ") + remote, c => { using var f = File.OpenRead(d.FileName); c.Upload(f, remote); });
        }

        private async void Run(string done, Action<ScpClient> job)
        {
            if (_busy || _disposed) return;
            _busy = true; _cancelled = false; _path.IsEnabled = false;
            Status(Tr("Bağlanılıyor…"));
            try
            {
                if (_client?.IsConnected != true)
                {
                    State = TabState.Connecting;
                    _client?.Dispose();
                    var c = await _route.ConnectAsync(Session!, _login, i => new ScpClient(i, new Quote()));
                    if (_disposed) { c.Dispose(); return; }
                    c.Downloading += (_, e) => Progress(e.Downloaded, e.Size); c.Uploading += (_, e) => Progress(e.Uploaded, e.Size);
                    _client = c; State = TabState.Connected;
                }
                Status(Tr("Aktarılıyor…")); _cancel.Visibility = Visibility.Visible;
                var client = _client;
                await Task.Run(() => job(client));
                if (!_disposed) Status(done);
            }
            catch (Exception e)
            {
                if (_disposed) return;
                Status(_cancelled ? Tr("İptal edildi.") : _route.Error ?? SshSupport.Describe(e), true);
                // A broken off transfer leaves the channel in an unknown state.
                var c = _client; _client = null; if (c != null) _ = Task.Run(c.Dispose);
                State = TabState.Closed;
            }
            finally { _busy = false; _path.IsEnabled = true; _cancel.Visibility = Visibility.Collapsed; }
        }

        private void Progress(long done, long total)
        {
            if (_cancelled || _disposed) throw new OperationCanceledException();
            if ((DateTime.UtcNow - _last).TotalMilliseconds < 150) return;
            _last = DateTime.UtcNow;
            Dispatcher.BeginInvoke(new Action(() => { if (_busy) Status($"{LogInfo.FormatSize(done)} / {LogInfo.FormatSize(total)}"); }));
        }

        /// <summary>Quotes confuse the parsers of network devices, so they are used only when a name needs them.</summary>
        private sealed class Quote : IRemotePathTransformation
        {
            public string Transform(string path) => Regex.IsMatch(path, @"^[\w./:~\-]+$") ? path : RemotePathTransformation.ShellQuote.Transform(path);
        }

        public override void Activated() => _path.Focus();
        public override void Dispose() { _disposed = true; var c = _client; _client = null; if (c != null) Task.Run(c.Dispose); _route.Dispose(); }
    }
}
