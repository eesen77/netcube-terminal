using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using NetcubeTerm.Net;

namespace NetcubeTerm.Views
{
    /// <summary>Fetches the configuration of many devices and keeps every version that differs.</summary>
    public sealed class ConfigTab : TabView
    {
        public sealed class Row : INotifyPropertyChanged
        {
            public Session Session = null!;
            public List<LogInfo> Versions = new();
            private string _status = "";
            public event PropertyChangedEventHandler? PropertyChanged;
            public string Name => Session.DisplayName;
            public string Address => Session.HostKeyId;
            public string Folder { get; set; } = "";
            public string Device => Session.Device == DeviceProfile.Custom ? Session.DeviceCommands : DeviceProfile.Find(Session.Device, "")?.Name ?? "–";
            public string Last => Versions.Count == 0 ? "" : Versions[0].Started.ToString("dd.MM.yyyy HH:mm");
            public int Count => Versions.Count;
            public string Auto => Session.AutoConfig ? "✓" : "";
            public string Status { get => _status; set { _status = value; Refresh(); } }
            public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }

        private readonly ConfigStore _store = new(App.Vault, App.ConfigDir);
        private readonly ListView _list = new() { SelectionMode = SelectionMode.Extended };
        private readonly TextBox _filter = new() { Tag = Tr("Ad, adres, klasör ya da etikete göre ara…"), MinWidth = 180 };
        private readonly TextBlock _status = new() { Margin = new Thickness(12, 8, 12, 10), TextWrapping = TextWrapping.Wrap };
        private readonly Button _run, _stopButton, _type, _auto;
        private readonly Action<Session, ConfigStore> _history;
        private List<Row> _rows = new();
        private CancellationTokenSource? _stop;

        public ConfigTab(Action<Session, ConfigStore> history, Action<List<Row>> audit)
        {
            _history = history; Title = Tr("Yapılandırma yedeği"); Glyph = "\uE9D5";
            var bar = new DockPanel { Margin = new Thickness(10) }; var buttons = new WrapPanel();
            Button Add(string text, Action act) { var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0) }; b.Click += (_, _) => act(); buttons.Children.Add(b); return b; }
            _run = Add(Tr("Seçilenleri yedekle"), Run); _run.Style = (Style)FindResource("Primary");
            _stopButton = Add(Tr("Durdur"), () => _stop?.Cancel()); _stopButton.Visibility = Visibility.Collapsed;
            _type = Add(Tr("Cihaz türü…"), ChooseType);
            _auto = Add(Tr("Günlük yedek…"), Schedule);
            Add(Tr("Geçmiş ve farklar"), History);
            Add(Tr("Denetle"), () => { var rows = Selected(); if (!None(rows)) audit(rows); }).ToolTip = Tr("Son yedekleri güvenlik açısından denetler; cihaza bağlanmaz");
            AutomationProperties.SetName(_filter, Tr("Cihaz ara"));
            DockPanel.SetDock(buttons, Dock.Right); bar.Children.Add(buttons); _filter.Margin = new Thickness(0, 0, 8, 0); bar.Children.Add(_filter);
            _filter.TextChanged += (_, _) => ApplyFilter();
            var view = new GridView();
            foreach (var (h, p, w) in new[] { (Tr("Ad"), "Name", 140.0), (Tr("Adres"), "Address", 130.0), (Tr("Durum"), "Status", 260.0), (Tr("Cihaz türü"), "Device", 150.0), (Tr("Son değişiklik"), "Last", 120.0), (Tr("Sürüm"), "Count", 55.0), (Tr("Günlük"), "Auto", 55.0), (Tr("Klasör"), "Folder", 150.0) })
                view.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = new Binding(p) { Mode = BindingMode.OneWay } });
            _list.View = view; AutomationProperties.SetName(_list, Tr("Cihazlar"));
            _list.MouseDoubleClick += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is Row) History(); };
            _status.Paint(TextBlock.ForegroundProperty, "Muted");
            _status.Text = Tr("SSH ve Telnet oturumları listelenir. Cihazları seçin (Ctrl+A: hepsi), türlerini belirleyin, yedekleyin. Yalnızca okuma komutları gönderilir; sonuçlar şifreli saklanır.");
            if (App.Vault.Data.Root.All().Any(s => s.AutoConfig)) _status.Text = ScheduleText();
            var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(bar); root.Children.Add(_status); root.Children.Add(_list); Content = root;
        }

        public void Find(string text) => _filter.Text = text;

        public override string? CloseWarning => _stop != null ? Tr("Yapılandırma yedeği sürüyor. Durdurulup sekme kapatılsın mı?") : null;
        public override void Activated() { if (_stop == null) Load(); }

        private async void Load()
        {
            var all = await Task.Run(_store.List);
            if (_stop != null) return;
            var old = _rows.ToDictionary(r => r.Session.Id, r => r.Status);
            _rows = ConfigJob.Rows(all, s => true); foreach (var r in _rows) if (old.TryGetValue(r.Session.Id, out var st)) r.Status = st;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var q = _filter.Text.Trim(); var selected = new HashSet<string>(Selected().Select(r => r.Session.Id));
            _list.ItemsSource = _rows.Where(r => q.Length == 0 || $"{r.Name} {r.Address} {r.Folder} {r.Session.Tags}".IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            foreach (Row r in _list.Items) if (selected.Contains(r.Session.Id)) _list.SelectedItems.Add(r);
        }

        private List<Row> Selected() => _list.SelectedItems.Cast<Row>().ToList();
        private bool None(List<Row> rows) { if (rows.Count == 0) _status.Text = Tr("Önce listeden cihaz seçin."); return rows.Count == 0; }

        private void ChooseType()
        {
            var rows = Selected(); if (None(rows)) return;
            var menu = new ContextMenu { PlacementTarget = _type, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, Action act) { var m = new MenuItem { Header = text }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            void Set(string id, string commands) { foreach (var r in rows) { r.Session.Device = id; r.Session.DeviceCommands = commands; r.Refresh(); } App.SaveVault(); }
            foreach (var p in DeviceProfile.All) Add(p.Name, () => Set(p.Id, ""));
            Add(Tr("Özel komut…"), () =>
            {
                var text = Ui.Prompt(Tr("Özel komut"), Tr("Noktalı virgülle ayrılmış komutlar. Sonuncusunun çıktısı saklanır; öncekiler sayfalamayı kapatmak içindir. Komutlar cihazda olduğu gibi çalışır."), rows[0].Session.DeviceCommands.Length > 0 ? rows[0].Session.DeviceCommands : "terminal length 0; show running-config");
                if (DeviceProfile.Find(DeviceProfile.Custom, text ?? "") != null) Set(DeviceProfile.Custom, text!.Trim());
            });
            menu.IsOpen = true;
        }

        private void History()
        {
            var rows = Selected(); if (None(rows)) return;
            if (rows[0].Versions.Count == 0) { _status.Text = Tr("Bu cihazın henüz yapılandırma yedeği yok."); return; }
            _history(rows[0].Session, _store);
        }

        private async void Run()
        {
            if (_stop != null) return;
            var rows = Selected(); if (None(rows)) return;
            if (ConfigJob.Running) { _status.Text = Tr("Otomatik yedek şu an sürüyor; bitince yeniden deneyin."); return; }
            if (rows.Count > 1 && !Ui.Confirm(TrF($"{rows.Count} cihaza bağlanıp yapılandırmaları alınsın mı?"))) return;
            using var stop = _stop = new CancellationTokenSource();
            _run.IsEnabled = _type.IsEnabled = false; _stopButton.Visibility = Visibility.Visible;
            try { await new ConfigJob(_store, stop, t => _status.Text = t).RunAsync(rows); }
            finally { _stop = null; _run.IsEnabled = _type.IsEnabled = true; _stopButton.Visibility = Visibility.Collapsed; }
        }

        private void Schedule()
        {
            var rows = Selected(); var data = App.Vault.Data; var menu = new ContextMenu { PlacementTarget = _auto, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, Action act) { var m = new MenuItem { Header = text }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            void Set(bool on)
            {
                if (None(rows)) return;
                foreach (var r in rows) { r.Session.AutoConfig = on && r.Session.Device.Length > 0; r.Refresh(); }
                App.SaveVault(); int without = on ? rows.Count(r => r.Session.Device.Length == 0) : 0;
                _status.Text = without > 0 ? TrF($"{without} cihazın türü seçilmemiş; onlar eklenmedi.") : ScheduleText();
            }
            Add(Tr("Seçilenleri her gün yedekle"), () => Set(true)); Add(Tr("Seçilenleri günlük yedekten çıkar"), () => Set(false));
            Add(TrF($"Saat: {data.ConfigHour:00}:00…"), () =>
            {
                var t = Ui.Prompt(Tr("Günlük yedek saati"), Tr("Saat (0-23). Program o saatte kapalıysa, o gün ilk açıldığında alınır."), data.ConfigHour.ToString());
                if (t != null && int.TryParse(t.Trim(), out var h) && h >= 0 && h < 24) { data.ConfigHour = h; App.SaveVault(); _status.Text = ScheduleText(); }
            });
            menu.IsOpen = true;
        }

        private static string ScheduleText()
        {
            var data = App.Vault.Data; int n = data.Root.All().Count(s => s.AutoConfig);
            return (n == 0 ? Tr("Günlük yedekte cihaz yok.") : TrF($"{n} cihaz, program açıkken her gün {data.ConfigHour:00}:00 sonrasında yedeklenir.")) + (data.LastConfigResult.Length > 0 ? "\n" + Tr("Son günlük yedek: ") + data.LastConfigResult : "");
        }

        /// <summary>The daily job changed what is stored.</summary>
        public void Reload() { if (_stop == null) { Load(); _status.Text = ScheduleText(); } }

        public override void Dispose() => _stop?.Cancel();
    }

    /// <summary>Fetches the configurations of a set of devices, a few at a time. One job at a time; UI thread only.</summary>
    public sealed class ConfigJob
    {
        private const int Parallel = 4, MaxRefusals = 3;
        private readonly ConfigStore _store; private readonly CancellationTokenSource _stop; private readonly Action<string> _progress;
        public static bool Running { get; private set; }
        public List<ConfigTab.Row> Changed { get; } = new();
        public List<ConfigTab.Row> Failed { get; } = new();
        public int Same { get; private set; }

        public ConfigJob(ConfigStore store, CancellationTokenSource stop, Action<string> progress) { _store = store; _stop = stop; _progress = progress; }

        /// <summary>SSH and Telnet sessions with their stored versions, ordered by folder and name.</summary>
        public static List<ConfigTab.Row> Rows(List<LogInfo> all, Func<Session, bool> which)
        {
            var data = App.Vault.Data; var ids = new HashSet<string>(data.Root.All().Select(s => s.Id));
            return data.Root.All().Where(s => (s.Protocol == Protocol.Ssh || s.Protocol == Protocol.Telnet) && which(s)).Select(s =>
            {
                var path = data.Root.PathTo(s.Id); path.Reverse();
                return new ConfigTab.Row { Session = s, Folder = string.Join(" / ", path.Skip(1).Select(f => f.Name)), Versions = ConfigStore.Of(s, all, ids.Contains) };
            }).OrderBy(r => r.Folder, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Whether the daily backup is due: its hour has passed and it has not run since.</summary>
        public static bool Due(DateTime now, DateTime last, int hour) => now >= now.Date.AddHours(hour) && last < now.Date.AddHours(hour);

        public async Task RunAsync(List<ConfigTab.Row> rows)
        {
            if (Running) return;
            Running = true;
            foreach (var r in rows) r.Status = Tr("Sırada");
            int done = 0; var refusals = new Dictionary<string, int>(); string? guard = null;
            try
            {
                var queue = new Queue<ConfigTab.Row>(rows);
                await Task.WhenAll(Enumerable.Range(0, Parallel).Select(async _ =>
                {
                    while (queue.Count > 0 && !_stop.IsCancellationRequested)
                    {
                        var r = queue.Dequeue(); string user = "";
                        try
                        {
                            var s = Route.Stored(r.Session); user = s.Username;
                            r.Status = Tr("Bağlanılıyor…");
                            var text = await Fetch(r, s, _stop.Token);
                            bool first = r.Versions.Count == 0;
                            bool added = await Task.Run(() => _store.Add(r.Session, text, r.Versions.FirstOrDefault()));
                            if (added) { Changed.Add(r); r.Versions = ConfigStore.Of(r.Session, await Task.Run(_store.List), id => App.Vault.Data.FindById(id) != null); } else Same++;
                            r.Status = first ? Tr("İlk yedek alındı") : added ? Tr("DEĞİŞMİŞ: yeni sürüm saklandı") : Tr("Değişiklik yok");
                            refusals[user] = 0;
                        }
                        catch (OperationCanceledException) { r.Status = Tr("Durduruldu"); }
                        catch (Exception e)
                        {
                            Failed.Add(r); r.Status = Tr("Hata: ") + SshSupport.Describe(e);
                            // The same wrong password on many devices can lock a central account.
                            if (Refused(e)) { refusals.TryGetValue(user, out var n); if ((refusals[user] = n + 1) >= MaxRefusals) { guard = user; _stop.Cancel(); } }
                        }
                        done++; _progress(TrF($"{done} / {rows.Count}  ·  yeni ya da değişmiş {Changed.Count}, aynı {Same}, hatalı {Failed.Count}"));
                    }
                    while (queue.Count > 0) queue.Dequeue().Status = Tr("Durduruldu");
                }));
                if (guard != null) _progress(TrF($"{done} / {rows.Count}  ·  yeni ya da değişmiş {Changed.Count}, aynı {Same}, hatalı {Failed.Count}") + "  ·  " + TrF($"\"{guard}\" girişi art arda {MaxRefusals} kez reddedildi; hesap kilitlenmesin diye durduruldu."));
            }
            finally { Running = false; }
        }

        /// <summary>Whether a login was refused somewhere on the way.</summary>
        internal static bool Refused(Exception? e) { for (; e != null; e = e.InnerException) if (e is DeviceLoginException || e is Renci.SshNet.Common.SshAuthenticationException) return true; return false; }

        private static async Task<string> Fetch(ConfigTab.Row r, Session s, CancellationToken stop)
        {
            var profile = DeviceProfile.Find(s.Device, s.DeviceCommands) ?? throw new InvalidOperationException(Tr("Cihaz türü seçilmemiş."));
            using var route = new Route { Unattended = true };
            ITerminalConnection c; TelnetLogin? login = null;
            if (s.Protocol == Protocol.Telnet)
            {
                var at = await route.OpenAsync(r.Session);
                c = new TelnetConnection(at.Host, at.Port); login = new TelnetLogin(s.Username, s.Password);
            }
            else
            {
                var client = await route.ConnectAsync(r.Session, new Login(), i => new Renci.SshNet.SshClient(i));
                var plain = s.Clone(); plain.Tunnels = new List<Tunnel>();
                c = new SshConnection(plain, client, _ => { });
            }
            r.Status = Tr("Yapılandırma alınıyor…");
            try { return await Task.Run(() => new ConfigReader(c, profile, s.EnablePassword, login, stop).Read()); }
            catch (Exception) when (route.Error != null) { throw new IOException(route.Error); }
            finally { _ = Task.Run(c.Dispose); }
        }
    }

    /// <summary>Versions of one device: shows one, or the differences between two.</summary>
    public sealed class ConfigHistoryTab : TabView
    {
        private readonly ConfigStore _store; private readonly Session _s;
        private readonly ListBox _versions = new() { Width = 190, SelectionMode = SelectionMode.Extended, Margin = new Thickness(0, 0, 10, 0) };
        private readonly TextEditor _view = new() { IsReadOnly = true, ShowLineNumbers = false, Padding = new Thickness(8), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly CheckBox _whole = new() { Content = Tr("Değişmeyen satırları da göster"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        private readonly TextBlock _info = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Painter _painter = new();
        private int _turn;

        public ConfigHistoryTab(Session s, ConfigStore store)
        {
            _s = s; _store = store; Title = Tr("Farklar") + " · " + s.DisplayName; Glyph = "\uE9D5";
            _view.TextArea.TextView.LineTransformers.Add(_painter); _view.TextArea.TextView.BackgroundRenderers.Add(_painter);
            _versions.Paint(BackgroundProperty, "Panel").Paint(ForegroundProperty, "Fg").Paint(BorderBrushProperty, "Line");
            _view.Paint(BackgroundProperty, "Bg").Paint(ForegroundProperty, "Fg");
            AutomationProperties.SetName(_versions, Tr("Sürümler"));
            _view.FontSize = App.Vault.Data.FontSize; SetFont();
            var export = new Button { Content = Tr("Metin olarak dışa aktar"), Margin = new Thickness(0, 0, 14, 0) }; export.Click += (_, _) => Export();
            var delete = new Button { Content = Tr("Sil"), Margin = new Thickness(0, 0, 14, 0) }; delete.Click += (_, _) => Delete();
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) }; bar.Children.Add(export); bar.Children.Add(delete); bar.Children.Add(_whole); bar.Children.Add(_info);
            _info.Paint(TextBlock.ForegroundProperty, "Muted");
            var root = new DockPanel { Margin = new Thickness(10) }; DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(_versions, Dock.Left);
            root.Children.Add(bar); root.Children.Add(_versions); root.Children.Add(_view); Content = root;
            _versions.SelectionChanged += (_, _) => Show(); _whole.Click += (_, _) => Show();
            Loaded += (_, _) => { if (_versions.Items.Count == 0) Load(); };
        }

        private async void Load()
        {
            var all = await Task.Run(_store.List);
            foreach (var v in ConfigStore.Of(_s, all, id => App.Vault.Data.FindById(id) != null)) _versions.Items.Add(new ListBoxItem { Content = v.Started.ToString("dd.MM.yyyy HH:mm:ss"), Tag = v });
            if (_versions.Items.Count > 0) _versions.SelectedIndex = 0;
        }

        /// <summary>Two marked versions are compared with each other, a single one with the version before it.</summary>
        private async void Show()
        {
            var all = _versions.Items.Cast<ListBoxItem>().ToList(); var sel = all.Where(i => i.IsSelected).ToList();
            if (sel.Count == 0) return;
            var after = (LogInfo)sel[0].Tag; int next = all.IndexOf(sel[0]) + 1;
            var before = sel.Count > 1 ? (LogInfo)sel[sel.Count - 1].Tag : next < all.Count ? (LogInfo)all[next].Tag : null;
            int turn = ++_turn;
            try
            {
                var lines = await Task.Run(() =>
                {
                    var b = Split(_store.Read(after));
                    return before == null ? b.Select(t => new DiffLine { Kind = ' ', Text = t }).ToList() : TextDiff.Compare(Split(_store.Read(before)), b);
                });
                if (turn != _turn) return;
                int plus = lines.Count(l => l.Kind == '+'), minus = lines.Count(l => l.Kind == '-');
                _info.Text = before == null ? Tr("İlk sürüm; karşılaştırılacak öncesi yok.") : TrF($"{before.Started:dd.MM.yyyy HH:mm} → {after.Started:dd.MM.yyyy HH:mm}  ·  {plus} satır eklendi, {minus} satır silindi");
                if (before != null && _whole.IsChecked != true) lines = TextDiff.Shorten(lines);
                _painter.Lines = lines;
                _view.Text = string.Join("\n", lines.Select(l => before == null ? l.Text : l.Kind == '@' ? l.Text : l.Kind + " " + l.Text));
                _view.ScrollToHome();
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { if (turn == _turn) { _info.Text = e.Message; _view.Text = ""; } }
        }

        private static string[] Split(string t) => t.TrimEnd('\n').Split('\n');

        private void Export()
        {
            if (_versions.SelectedItem is not ListBoxItem { Tag: LogInfo v }) return;
            var d = new Microsoft.Win32.SaveFileDialog { Filter = Tr("Metin dosyası|*.txt"), FileName = SftpTab.SafeName($"{_s.DisplayName}-{v.Started:yyyyMMdd-HHmm}.txt"), Title = Tr("Şifresiz metin olarak kaydet") };
            if (d.ShowDialog() != true) return;
            try { File.WriteAllText(d.FileName, _store.Read(v).Replace("\n", "\r\n"), new System.Text.UTF8Encoding(false)); }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { Ui.Error(e.Message); }
        }

        private void Delete()
        {
            var sel = _versions.SelectedItems.Cast<ListBoxItem>().ToList();
            if (sel.Count == 0 || !Ui.Confirm(TrF($"{sel.Count} yapılandırma sürümü kalıcı olarak silinsin mi?"), true)) return;
            foreach (var i in sel) try { File.Delete(((LogInfo)i.Tag).Path); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(e.Message); }
            _versions.Items.Clear(); _painter.Lines = new List<DiffLine>(); _view.Text = _info.Text = ""; Load();
        }

        public override void SetFontSize(int px) => _view.FontSize = px;
        public override void SetFont() => _view.FontFamily = new FontFamily(App.Vault.Data.FontFamily + ", Cascadia Mono, Consolas");
        public override void ThemeChanged() { base.ThemeChanged(); _view.TextArea.TextView.Redraw(); }
        public override void Dispose() { }

        private sealed class Painter : DocumentColorizingTransformer, IBackgroundRenderer
        {
            public List<DiffLine> Lines = new();
            private static Color? Of(char kind) => kind == '+' ? ((SolidColorBrush)Ui.Brush("Ok")).Color : kind == '-' ? ((SolidColorBrush)Ui.Brush("Danger")).Color : (Color?)null;
            protected override void ColorizeLine(DocumentLine line)
            {
                if (line.LineNumber > Lines.Count || line.Length == 0) return;
                var brush = Of(Lines[line.LineNumber - 1].Kind) is { } c ? new SolidColorBrush(c) : Lines[line.LineNumber - 1].Kind == '@' ? Ui.Brush("Muted") : null;
                if (brush != null) ChangeLinePart(line.Offset, line.EndOffset, e => e.TextRunProperties.SetForegroundBrush(brush));
            }
            public KnownLayer Layer => KnownLayer.Background;
            public void Draw(TextView view, DrawingContext dc)
            {
                view.EnsureVisualLines();
                foreach (var v in view.VisualLines)
                {
                    int n = v.FirstDocumentLine.LineNumber;
                    if (n > Lines.Count || Of(Lines[n - 1].Kind) is not { } c) continue;
                    c.A = 36;
                    dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(0, v.VisualTop - view.ScrollOffset.Y, view.ActualWidth, v.Height));
                }
            }
        }
    }
}
