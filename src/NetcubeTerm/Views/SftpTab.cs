using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using Session = NetcubeTerm.Core.Session;

namespace NetcubeTerm.Views
{
    public sealed class SftpTab : TabView
    {
        public sealed class Row
        {
            public ISftpFile File = null!;
            public string Name => File.Name;
            public string Icon => File.IsDirectory ? "\uE8B7" : File.IsSymbolicLink ? "\uE71B" : "\uE8A5";
            public string Size => File.IsDirectory ? "" : LogInfo.FormatSize(File.Length);
            public string Modified => File.LastWriteTime.ToString("dd.MM.yyyy HH:mm");
        }

        private readonly TextBox _path = new() { Margin = new Thickness(6, 0, 6, 0) };
        private readonly ListView _list = new() { AllowDrop = true, SelectionMode = SelectionMode.Extended };
        private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly DockPanel _bar = new() { Margin = new Thickness(8) };
        private readonly Button _cancel = new() { Content = Tr("İptal"), Visibility = Visibility.Collapsed, Padding = new Thickness(10, 2, 10, 2) };
        private readonly SftpLink _link;
        private string _cwd = "/";
        private bool _busy, _disposed;
        private volatile bool _cancelled;
        private DateTime _lastProgress;

        public SftpTab(Session s)
        {
            _link = new SftpLink(s);
            Session = s; Title = "SFTP · " + s.DisplayName; Glyph = Ui.Glyph(Protocol.Sftp);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Tool("\uE74A", Tr("Üst klasör"), () => Navigate(ParentPath(_cwd))));
            left.Children.Add(Tool("\uE72C", Tr("Yenile / yeniden bağlan"), () => Navigate(_cwd)));
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(Tool("\uE898", Tr("Yükle"), PickUpload));
            right.Children.Add(Tool("\uE896", Tr("Seçilenleri indir (çift tıklama)"), Download));
            right.Children.Add(Tool("\uE8F4", Tr("Yeni klasör"), NewFolder));
            right.Children.Add(Tool("\uE8AC", Tr("Yeniden adlandır (F2)"), Rename));
            right.Children.Add(Tool("\uE74D", Tr("Sil (Del)"), Delete));
            DockPanel.SetDock(left, Dock.Left); DockPanel.SetDock(right, Dock.Right);
            _bar.Children.Add(left); _bar.Children.Add(right); _bar.Children.Add(_path);
            _path.KeyDown += (_, e) => { if (e.Key == Key.Enter) Navigate(_path.Text.Trim()); };

            var icon = new FrameworkElementFactory(typeof(TextBlock));
            icon.SetValue(TextBlock.FontFamilyProperty, FindResource("Icons"));
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            icon.SetBinding(TextBlock.TextProperty, new Binding("Icon"));
            var view = new GridView();
            view.Columns.Add(new GridViewColumn { Width = 34, CellTemplate = new DataTemplate { VisualTree = icon } });
            foreach (var (h, p, w) in new[] { (Tr("Ad"), "Name", 380.0), (Tr("Boyut"), "Size", 100.0), (Tr("Değiştirilme"), "Modified", 150.0) })
                view.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = new Binding(p) });
            _list.View = view;
            _list.MouseDoubleClick += (_, e) =>
            {
                if ((e.OriginalSource as FrameworkElement)?.DataContext is not Row r) return;
                if (r.File.IsDirectory || r.File.IsSymbolicLink) Navigate(r.File.FullName); else Download();
            };
            _list.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Delete) Delete(); else if (e.Key == Key.F2) Rename();
                else if (e.Key == Key.Back) Navigate(ParentPath(_cwd)); else if (e.Key == Key.F5) Navigate(_cwd);
            };
            _list.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            _list.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Upload(files); };

            _cancel.Click += (_, _) => _cancelled = true;
            var foot = new DockPanel { Margin = new Thickness(12, 6, 12, 6), Height = 24 };
            DockPanel.SetDock(_cancel, Dock.Right);
            foot.Children.Add(_cancel); foot.Children.Add(_status);
            var root = new DockPanel();
            DockPanel.SetDock(_bar, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(_bar); root.Children.Add(foot); root.Children.Add(_list);
            Content = root;
            Loaded += FirstLoad;
        }

        private void FirstLoad(object s, RoutedEventArgs e) { Loaded -= FirstLoad; Dispatcher.BeginInvoke(new Action(() => Navigate(""))); }

        private Button Tool(string glyph, string tip, Action action)
        {
            var b = new Button { Content = glyph, ToolTip = tip, Style = (Style)FindResource("IconButton") };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => action();
            return b;
        }

        private static string ParentPath(string p) { int i = p.TrimEnd('/').LastIndexOf('/'); return i <= 0 ? "/" : p.Substring(0, i); }
        private static string Join(string dir, string name) => dir.TrimEnd('/') + "/" + name;

        /// <summary>Runs one job at a time off the UI thread, connecting first if needed, and refreshes the listing.</summary>
        private async void Run(string status, Action<SftpClient>? job, string? navigateTo = null)
        {
            if (_busy || _disposed) return;
            _busy = true; _cancelled = false; _bar.IsEnabled = _list.IsEnabled = false;
            _status.Text = status; _status.Paint(TextBlock.ForegroundProperty, "Muted");
            _cancel.Visibility = job != null ? Visibility.Visible : Visibility.Collapsed;
            string? error = null;
            try
            {
                if (!_link.IsConnected) State = TabState.Connecting;
                var client = await _link.GetAsync();
                try { if (job != null) await Task.Run(() => job(client)); }
                catch (OperationCanceledException) { error = Tr("İşlem iptal edildi."); }
                catch (Exception e) when (client.IsConnected) { error = SshSupport.Describe(e); }
                var target = navigateTo ?? _cwd;
                var rows = await Task.Run(() =>
                {
                    // Resolves "..", relative input and links to the real path.
                    client.ChangeDirectory(target.Length == 0 ? "." : target);
                    return client.ListDirectory(client.WorkingDirectory).Where(f => f.Name != "." && f.Name != "..")
                        .OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Select(f => new Row { File = f }).ToList();
                });
                if (_disposed) return;
                _cwd = _path.Text = client.WorkingDirectory;
                _list.ItemsSource = rows;
                _status.Text = TrF($"{rows.Count} öğe");
            }
            catch (Exception e)
            {
                error = SshSupport.Describe(e);
            }
            finally
            {
                _busy = false;
                if (!_disposed)
                {
                    _bar.IsEnabled = _list.IsEnabled = true; _cancel.Visibility = Visibility.Collapsed;
                    if (error != null) { _status.Text = error; _status.Paint(TextBlock.ForegroundProperty, "Danger"); }
                    State = _link.IsConnected ? TabState.Connected : TabState.Closed;
                }
            }
        }

        private void Navigate(string path) => Run(Tr("Yükleniyor…"), null, path);
        private List<ISftpFile> Selected() => _list.SelectedItems.Cast<Row>().Select(r => r.File).ToList();

        private void Progress(string name, ulong done, long total)
        {
            if (_cancelled || _disposed) throw new OperationCanceledException();
            if ((DateTime.UtcNow - _lastProgress).TotalMilliseconds < 150) return;
            _lastProgress = DateTime.UtcNow;
            Dispatcher.BeginInvoke(new Action(() => { if (_busy) _status.Text = $"{name}  {LogInfo.FormatSize((long)done)} / {LogInfo.FormatSize(total)}"; }));
        }

        private void PickUpload()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Tr("Yüklenecek dosyalar") };
            if (d.ShowDialog() == true) Upload(d.FileNames);
        }

        private void Upload(string[] paths)
        {
            var existing = new HashSet<string>(_list.Items.Cast<Row>().Select(r => r.Name));
            var clash = paths.Select(p => Path.GetFileName(p)).Where(existing.Contains).ToList();
            if (clash.Count > 0 && !Ui.Confirm(Tr("Sunucudaki şu öğelerin üzerine yazılsın mı?\n\n") + string.Join("\n", clash.Take(10)), true)) return;
            var dir = _cwd;
            Run(Tr("Yükleniyor…"), c => { foreach (var p in paths) UploadOne(c, p, Join(dir, Path.GetFileName(p))); });
        }

        private void UploadOne(SftpClient c, string local, string remote)
        {
            var attr = System.IO.File.GetAttributes(local);
            if (attr.HasFlag(FileAttributes.Directory))
            {
                if (attr.HasFlag(FileAttributes.ReparsePoint)) return; // junctions can loop
                if (!c.Exists(remote)) c.CreateDirectory(remote);
                foreach (var e in Directory.GetFileSystemEntries(local)) UploadOne(c, e, Join(remote, Path.GetFileName(e)));
                return;
            }
            using var fs = System.IO.File.OpenRead(local);
            Transfer(fs, () => c.Open(remote, FileMode.Create, FileAccess.Write), Path.GetFileName(local), fs.Length);
        }

        private void Transfer(Stream from, Func<Stream> open, string name, long total)
        {
            using var to = open();
            var buf = new byte[256 * 1024]; ulong done = 0; int n;
            while ((n = from.Read(buf, 0, buf.Length)) > 0) { to.Write(buf, 0, n); done += (ulong)n; Progress(name, done, total); }
        }

        private void Download()
        {
            var files = Selected();
            if (files.Count == 0) return;
            using var d = new System.Windows.Forms.FolderBrowserDialog { Description = Tr("İndirilecek klasör") };
            if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            var clash = files.Where(f => { var p = Path.Combine(d.SelectedPath, SafeName(f.Name)); return System.IO.File.Exists(p) || Directory.Exists(p); }).Select(f => f.Name).ToList();
            if (clash.Count > 0 && !Ui.Confirm(Tr("Bu klasördeki şu öğelerin üzerine yazılsın mı?\n\n") + string.Join("\n", clash.Take(10)), true)) return;
            var target = d.SelectedPath;
            Run(Tr("İndiriliyor…"), c => { foreach (var f in files) DownloadOne(c, f, target, true); });
        }

        private void DownloadOne(SftpClient c, ISftpFile f, string dir, bool top)
        {
            var local = Path.Combine(dir, SafeName(f.Name));
            if (f.IsDirectory)
            {
                Directory.CreateDirectory(local);
                foreach (var e in c.ListDirectory(f.FullName)) if (e.Name != "." && e.Name != "..") DownloadOne(c, e, local, false);
                return;
            }
            // Inside folders, skip links (they can loop) and devices or pipes (they never end).
            if (!f.IsRegularFile && !(top && f.IsSymbolicLink)) return;
            // A partial name keeps a cancelled download from looking complete or destroying the old file.
            var part = local + ".part";
            try
            {
                using (var remote = c.OpenRead(f.FullName)) Transfer(remote, () => System.IO.File.Create(part), f.Name, f.Length);
                if (System.IO.File.Exists(local)) System.IO.File.Delete(local);
                System.IO.File.Move(part, local);
            }
            finally { System.IO.File.Delete(part); }
        }

        /// <summary>The server chooses file names, so never let one leave the target folder.</summary>
        public static string SafeName(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var s = new string(name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).TrimEnd('.', ' ');
            return s.Length == 0 ? "_" : s;
        }

        private void NewFolder()
        {
            var n = Ui.Prompt(Tr("Yeni klasör"), Tr("Klasör adı:"));
            if (string.IsNullOrWhiteSpace(n)) return;
            var p = Join(_cwd, n!.Trim());
            Run(Tr("Oluşturuluyor…"), c => c.CreateDirectory(p));
        }

        private void Rename()
        {
            if (Selected() is not { Count: 1 } sel) return;
            var n = Ui.Prompt(Tr("Yeniden adlandır"), Tr("Yeni ad:"), sel[0].Name);
            if (string.IsNullOrWhiteSpace(n) || n == sel[0].Name) return;
            var p = Join(_cwd, n!.Trim());
            Run(Tr("Yeniden adlandırılıyor…"), c => c.RenameFile(sel[0].FullName, p));
        }

        private void Delete()
        {
            var sel = Selected();
            if (sel.Count == 0 || !Ui.Confirm(TrF($"Sunucudan kalıcı olarak silinsin mi?\n\n{string.Join("\n", sel.Take(10).Select(f => f.Name))}{(sel.Count > 10 ? TrF($"\n… toplam {sel.Count} öğe") : "")}"), true)) return;
            Run(Tr("Siliniyor…"), c => { foreach (var f in sel) DeleteOne(c, f); });
        }

        private void DeleteOne(SftpClient c, ISftpFile f)
        {
            if (_cancelled) throw new OperationCanceledException();
            if (f.IsDirectory && !f.IsSymbolicLink)
            {
                foreach (var e in c.ListDirectory(f.FullName)) if (e.Name != "." && e.Name != "..") DeleteOne(c, e);
                c.DeleteDirectory(f.FullName);
            }
            else c.DeleteFile(f.FullName);
        }

        public override void Dispose() { if (_disposed) return; _disposed = true; _link.Release(); }
    }
}
