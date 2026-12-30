using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NetcubeTerm.Core;
using NetcubeTerm.Net;

namespace NetcubeTerm.Views
{
    public partial class MainWindow : BrandWindow
    {
        /// <summary>Wraps a tab for the strip: a ListBox would try to host the view itself.</summary>
        public sealed class TabEntry : INotifyPropertyChanged
        {
            private bool _multi = true, _multiMode;
            public TabEntry(TabView view) { View = view; Frame = new Border { Child = view, BorderThickness = new Thickness(1), Visibility = Visibility.Hidden }; }
            public TabView View { get; }
            public Border Frame { get; }
            public event PropertyChangedEventHandler? PropertyChanged;
            public Action? MultiChanged;
            /// <summary>Whether MultiExec types into this terminal.</summary>
            public bool Multi { get => _multi; set { _multi = value; MultiChanged?.Invoke(); } }
            public bool MultiMode { set { _multiMode = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MultiVisibility))); } }
            public Visibility MultiVisibility => _multiMode && View is TerminalTab ? Visibility.Visible : Visibility.Collapsed;
        }

        private readonly ObservableCollection<TabEntry> _tabs = new();
        private readonly DispatcherTimer _fontSave = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _search = new() { Interval = TimeSpan.FromMilliseconds(180) };
        private readonly DispatcherTimer _monitor = new() { Interval = TimeSpan.FromSeconds(60) };
        private readonly Dictionary<string, Health> _health = new();
        private readonly Dictionary<string, List<Ellipse>> _dots = new();
        private readonly TabEntry?[] _panes = new TabEntry?[4];
        private int _layout = 1, _pane;
        private bool _multi, _checking, _restoring, _replacing;
        private readonly DispatcherTimer _daily = new() { Interval = TimeSpan.FromMinutes(1) };
        private System.Threading.CancellationTokenSource _dailyStop = new();
        private Point _dragStart;
        private object? _dragNode;

        private static Folder Root => App.Vault.Data.Root;

        public MainWindow()
        {
            InitializeComponent();
            Title = WelcomeName.Text = Brand.Name;
            VersionText.Content = "v" + Brand.Version;
            Logo.Source = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico"),
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).First();
            Strip.ItemsSource = _tabs;
            Login.SessionAdded += _ => RebuildTree();
            _search.Tick += (_, _) => { _search.Stop(); RebuildTree(); };
            _fontSave.Tick += (_, _) => { _fontSave.Stop(); App.SaveVault(); };
            PreviewKeyDown += OnShortcut;
            SourceInitialized += (_, _) => { System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)!.AddHook(KeepLayered); ApplyOpacity(App.Vault.Data.Opacity); };
            Closing += OnClosing;
            Loaded += (_, _) => { RestoreTabs(); _daily.Tick += (_, _) => DailyConfigs(); _daily.Start(); };
            Loaded += (_, _) => { if (App.Vault.Data.CheckUpdates && DateTime.UtcNow.Ticks - App.Vault.Data.LastUpdateCheck > TimeSpan.FromHours(20).Ticks) CheckUpdate(false); };
            RebuildTree();
            _monitor.Tick += (_, _) => CheckHosts();
            ApplyMonitor(); ApplyLayout();
            // Colours set from code; the rest follows by itself.
            Theme.Changed += () => { RebuildTree(); ApplyLayout(); ApplyMulti(); PaintMonitor(); foreach (var t in _tabs) t.View.ThemeChanged(); };
        }

        // ---- Session tree ----

        private void RebuildTree(object? select = null)
        {
            select ??= (Tree.SelectedItem as TreeViewItem)?.Tag;
            Tree.Items.Clear(); _dots.Clear();
            var favorites = Search.Text.Trim().Length > 0 ? new List<Session>() : Root.All().Where(s => s.Favorite).OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (favorites.Count > 0)
            {
                var top = Item(null, "\uE734", Tr("Sık kullanılanlar"), null); top.IsExpanded = _favoritesOpen;
                top.Expanded += (_, e) => { if (e.Source == top) _favoritesOpen = true; }; top.Collapsed += (_, e) => { if (e.Source == top) _favoritesOpen = false; };
                foreach (var s in favorites) top.Items.Add(Item(s, Ui.Glyph(s.Protocol), s.DisplayName, s.Endpoint));
                Tree.Items.Add(top);
            }
            AddChildren(Tree.Items, Root, Search.Text.Trim(), select);
        }

        private bool AddChildren(ItemCollection into, Folder folder, string filter, object? select)
        {
            bool filtering = filter.Length > 0;
            bool Match(params string[] t) => t.Any(x => x.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0);
            foreach (var f in folder.Folders.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = Item(f, "\uE8B7", f.Name, null);
                // A matching folder shows everything inside it.
                bool any = AddChildren(item.Items, f, filtering && Match(f.Name) ? "" : filter, select);
                if (filtering && !any && !Match(f.Name)) continue;
                item.IsExpanded = filtering || f.Expanded;
                item.Expanded += (_, e) => { if (e.Source == item && Search.Text.Length == 0) f.Expanded = true; };
                item.Collapsed += (_, e) => { if (e.Source == item && Search.Text.Length == 0) f.Expanded = false; };
                item.IsSelected = f == select;
                into.Add(item);
            }
            foreach (var s in folder.Sessions.OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            {
                if (filtering && !Match(s.Name, s.Endpoint, s.Notes, s.Tags)) continue;
                var item = Item(s, Ui.Glyph(s.Protocol), s.DisplayName, s.Notes.Length > 0 ? s.Endpoint + "\n\n" + s.Notes : s.Endpoint);
                item.IsSelected = s == select;
                into.Add(item);
            }
            return into.Count > 0;
        }

        private bool _favoritesOpen = true;

        private TreeViewItem Item(object? node, string glyph, string text, string? tip)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = tip, Background = Brushes.Transparent };
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), Foreground = Ui.Brush("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) });
            row.Children.Add(new TextBlock { Text = text });
            if (node is Session s)
            {
                if (s.Tags.Length > 0) row.Children.Add(new TextBlock { Text = s.Tags, Foreground = Ui.Brush("Muted"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
                var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(dot); if (!_dots.TryGetValue(s.Id, out var list)) _dots[s.Id] = list = new List<Ellipse>(); list.Add(dot); PaintDot(s.Id);
            }
            var item = new TreeViewItem { Header = row, Tag = node };
            System.Windows.Automation.AutomationProperties.SetName(item, text);
            return item;
        }

        private object? SelectedNode => (Tree.SelectedItem as TreeViewItem)?.Tag;
        private Folder TargetFolder => SelectedNode is Folder f ? f : SelectedNode is Session s ? Root.ParentOf(s) ?? Root : Root;

        private static TreeViewItem? ItemAt(object source)
        {
            var d = source as DependencyObject;
            while (d != null && d is not TreeViewItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as TreeViewItem;
        }

        private void Changed(object? select = null) { App.SaveVault(); RebuildTree(select); if (App.Vault.Data.MonitorHosts) CheckHosts(); }
        private void SearchChanged(object sender, TextChangedEventArgs e) { _search.Stop(); _search.Start(); }
        private void NewSessionClick(object sender, RoutedEventArgs e) => NewSession();
        private void NewFolderClick(object sender, RoutedEventArgs e) => NewFolder();

        private void NewSession() => NewSession(new Session());
        private void NewSession(Session template)
        {
            var target = TargetFolder;
            var d = new SessionDialog(template, Tr("Yeni oturum"), target);
            if (d.ShowDialog() != true) return;
            target.Sessions.Add(d.Result); target.Expanded = true;
            Changed(d.Result);
        }

        private void NewFolder()
        {
            var target = TargetFolder;
            var name = Ui.Prompt(Tr("Yeni klasör"), target == Root ? Tr("Klasör adı:") : TrF($"\"{target.Name}\" içinde yeni klasör adı:"));
            if (string.IsNullOrWhiteSpace(name)) return;
            var f = new Folder { Name = name!.Trim() };
            target.Folders.Add(f); target.Expanded = true;
            Changed(f);
        }

        private void EditNode(object node)
        {
            if (node is Folder f)
            {
                var name = Ui.Prompt(Tr("Yeniden adlandır"), Tr("Klasör adı:"), f.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                f.Name = name!.Trim();
                Changed(f);
            }
            else if (node is Session s && Root.ParentOf(s) is { } parent)
            {
                var d = new SessionDialog(s, Tr("Oturumu düzenle"));
                if (d.ShowDialog() != true) return;
                parent.Sessions[parent.Sessions.IndexOf(s)] = d.Result;
                Changed(d.Result);
            }
        }

        private void DuplicateNode(object node)
        {
            if (Root.ParentOf(node) is not { } parent) return;
            if (node is Folder f) { var c = f.DeepClone(); c.Name += " (kopya)"; parent.Folders.Add(c); Changed(c); }
            else if (node is Session s) { var c = s.Clone(); c.Id = Guid.NewGuid().ToString("N"); c.Name = s.DisplayName + " (kopya)"; parent.Sessions.Add(c); Changed(c); }
        }

        private void DeleteNode(object node)
        {
            if (Root.ParentOf(node) is not { } parent) return;
            static int Count(Folder x) => x.Sessions.Count + x.Folders.Sum(Count);
            if (node is Folder f)
            {
                int n = Count(f);
                if (!Ui.Confirm(TrF($"\"{f.Name}\" klasörü{(n > 0 ? TrF($" ve içindeki {n} oturum") : "")} silinsin mi?"), true)) return;
                parent.Folders.Remove(f);
            }
            else if (node is Session s)
            {
                if (!Ui.Confirm(TrF($"\"{s.DisplayName}\" oturumu silinsin mi?"), true)) return;
                parent.Sessions.Remove(s);
            }
            Changed();
        }

        private void TreeRightDown(object sender, MouseButtonEventArgs e)
        {
            var item = ItemAt(e.OriginalSource);
            var menu = new ContextMenu();
            void Add(string text, Action act, string key = "") { var m = new MenuItem { Header = text, InputGestureText = key }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            if (item?.Tag != null)
            {
                item.IsSelected = true; item.Focus();
                var node = item.Tag;
                if (node is Session s)
                {
                    Add(Tr("Bağlan"), () => Open(s), "Enter");
                    if (s.Protocol == Protocol.Ssh) Add(Tr("SFTP ile aç"), () => AddTab(new SftpTab(s)));
                    if (s.Protocol == Protocol.Ssh) Add(Tr("SCP ile dosya aktar"), () => AddTab(new ScpTab(s)));
                }
                if (node is Session { Protocol: Protocol.Ssh or Protocol.Telnet } device)
                {
                    Add(Tr("Yapılandırmayı denetle"), () => OpenPlan("audit", device));
                    Add(Tr("Değişiklik planla"), () => OpenPlan("routing", device));
                }
                if (node is Session fav) Add(fav.Favorite ? Tr("Sık kullanılanlardan çıkar") : Tr("Sık kullanılanlara ekle"), () => { fav.Favorite = !fav.Favorite; Changed(fav); });
                if (node is Folder settings) Add(Tr("Klasör ayarları (ortak giriş, atlama sunucusu)…"), () => { if (new FolderDialog(settings).ShowDialog() == true) Changed(settings); });
                Add(node is Folder ? Tr("Yeniden adlandır") : Tr("Düzenle"), () => EditNode(node), "F2");
                Add(Tr("Çoğalt"), () => DuplicateNode(node));
                Add(Tr("Sil"), () => DeleteNode(node), "Del");
            }
            else if (Tree.SelectedItem is TreeViewItem old) old.IsSelected = false;
            Add(Tr("Yeni oturum"), NewSession, "Ctrl+N");
            Add(Tr("Yeni klasör"), NewFolder);
            Tree.ContextMenu = menu;
        }

        private void TreeDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && ItemAt(e.OriginalSource)?.Tag is Session s) { e.Handled = true; Open(s); }
        }

        private void TreeKeyDown(object sender, KeyEventArgs e)
        {
            if (SelectedNode is not { } node) return;
            if (e.Key == Key.Enter && node is Session s) Open(s);
            else if (e.Key == Key.F2) EditNode(node);
            else if (e.Key == Key.Delete) DeleteNode(node);
            else return;
            e.Handled = true;
        }

        private void TreeMouseDown(object sender, MouseButtonEventArgs e) { _dragStart = e.GetPosition(null); _dragNode = ItemAt(e.OriginalSource)?.Tag; }

        private void TreeMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragNode == null) return;
            var d = e.GetPosition(null) - _dragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var node = _dragNode;
            DragDrop.DoDragDrop(Tree, new DataObject("NetcubeNode", "node"), DragDropEffects.Move);
            if (_dragNode == node) _dragNode = null;
        }

        private void TreeDragOver(object sender, DragEventArgs e)
        { e.Effects = _dragNode != null && e.Data.GetDataPresent("NetcubeNode") ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; }

        private void TreeDrop(object sender, DragEventArgs e)
        {
            if (_dragNode is not { } node) return;
            var over = ItemAt(e.OriginalSource)?.Tag;
            var target = over is Folder f ? f : over is Session s ? Root.ParentOf(s) ?? Root : Root;
            if (Root.Move(node, target)) { target.Expanded = true; Changed(node); }
        }

        // ---- Tabs ----

        private void Open(Session s, int at = -1) => AddTab(s.Protocol switch
        {
            Protocol.Rdp => new RdpTab(s), Protocol.Vnc => new VncTab(s), Protocol.Scp => new ScpTab(s), Protocol.Sftp => new SftpTab(s), Protocol.Browser => new BrowserTab(s), _ => (TabView)new TerminalTab(s, ZoomBy)
        }, at);

        /// <summary>Opens a scanned host, preferring a saved session for it because that one has the credentials.</summary>
        private void OpenFound(Session found)
        {
            Open(Root.All().FirstOrDefault(s => s.Protocol == found.Protocol && App.Vault.Data.Resolve(s).JumpId.Length == 0 && s.Port == found.Port
                && string.Equals(s.Host.TrimEnd('/'), found.Host.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) ?? found);
        }

        // ---- Tabs of the last run ----

        private void RememberTabs()
        {
            if (_restoring) return;
            static string Kind(TabView v) => v is SavedTab w ? w.Kind : v.Session!.Protocol != Protocol.Ssh ? "" : v is SftpTab ? "sftp" : v is ScpTab ? "scp" : "";
            App.Vault.Data.OpenTabs = _tabs.Where(t => t.View.Session != null && App.Vault.Data.FindById(t.View.Session.Id) != null && !(t.View is EditorTab)).Select(t => Kind(t.View) + ":" + t.View.Session!.Id).ToList();
        }

        private void OpenAs(Session s, string kind, int at = -1) { if (kind == "sftp") AddTab(new SftpTab(s), at); else if (kind == "scp") AddTab(new ScpTab(s), at); else Open(s, at); }

        private void RestoreTabs()
        {
            var data = App.Vault.Data; if (data.RestoreTabs == 0) return;
            _restoring = true;
            try
            {
                foreach (var id in data.OpenTabs.ToList())
                {
                    int i = id.IndexOf(':'); if (i < 0 || data.FindById(id.Substring(i + 1)) is not { } s) continue;
                    if (data.RestoreTabs == 2) OpenAs(s, id.Substring(0, i)); else AddTab(new SavedTab(s, id.Substring(0, i), Connect, ConnectAll));
                }
                if (_tabs.Count == 0) return;
                if (data.Panes > 1) SetLayout(data.Panes);
                Strip.SelectedItem = _tabs[0];
            }
            finally { _restoring = false; }
            RememberTabs();
        }

        /// <summary>Replaces a waiting tab with a connected one in the same place.</summary>
        private void Connect(SavedTab view)
        {
            var old = _tabs.FirstOrDefault(t => t.View == view); if (old == null) return;
            int at = _tabs.IndexOf(old), pane = Array.IndexOf(_panes, old);
            // The session may have been edited or deleted since.
            var s = App.Vault.Data.FindById(view.Session!.Id);
            if (s == null) { CloseTab(old); return; }
            bool selected = Strip.SelectedItem == old; var before = Strip.SelectedItem; var active = _pane;
            if (pane >= 0) _pane = pane;
            _replacing = true; try { OpenAs(s, view.Kind, at); } finally { _replacing = false; }
            CloseTab(old);
            if (!selected && before != null) { _pane = active; Strip.SelectedItem = before; }
        }

        private void ConnectAll() { foreach (var t in _tabs.Select(t => t.View).OfType<SavedTab>().ToList()) Connect(t); }

        private void AddTab(TabView view, int at = -1)
        {
            var entry = new TabEntry(view) { MultiMode = _multi, MultiChanged = ApplyMulti };
            Host.Children.Add(entry.Frame);
            view.StateChanged += () => { if (view.Session != null) PaintDot(view.Session.Id); ApplyMulti(); };
            view.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TabView.Title) && Strip.SelectedItem == entry) Title = $"{view.Title} – {Brand.Name}"; };
            // Clicking into a pane makes it the active one.
            view.IsKeyboardFocusWithinChanged += (_, e) => { if ((bool)e.NewValue && Array.IndexOf(_panes, entry) >= 0) Strip.SelectedItem = entry; };
            if (view is TerminalTab term) term.Typed += OnTyped;
            if (at < 0) _tabs.Add(entry); else _tabs.Insert(at, entry);
            RememberTabs();
            // Prefer an empty pane over replacing what is on screen.
            int free = Array.IndexOf(_panes, null, 0, _layout);
            if (free >= 0 && !_replacing) _pane = free;
            Strip.SelectedItem = entry;
            Strip.ScrollIntoView(entry);
        }

        private void StripChanged(object sender, SelectionChangedEventArgs e)
        {
            var entry = Strip.SelectedItem as TabEntry;
            if (entry != null)
            {
                int shown = Array.IndexOf(_panes, entry);
                if (shown >= 0) _pane = shown; else _panes[_pane] = entry;
            }
            ApplyLayout();
            Title = entry == null ? Brand.Name : $"{entry.View.Title} – {Brand.Name}";
            if (entry != null && !entry.View.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(new Action(entry.View.Activated), DispatcherPriority.Input);
        }

        private void StripWheel(object sender, MouseWheelEventArgs e)
        {
            DependencyObject d = Strip;
            while (d is not ScrollViewer && VisualTreeHelper.GetChildrenCount(d) > 0) d = VisualTreeHelper.GetChild(d, 0);
            if (d is ScrollViewer v) { v.ScrollToHorizontalOffset(v.HorizontalOffset - e.Delta); e.Handled = true; }
        }

        // ---- Split screen ----

        private void SetLayout(int panes)
        {
            var current = _panes[_pane];
            _layout = App.Vault.Data.Panes = panes;
            if (_pane >= panes) { _pane = 0; if (current != null) _panes[0] = current; }
            for (int i = panes; i < _panes.Length; i++) _panes[i] = null;
            foreach (var t in _tabs)
            {
                int free = Array.IndexOf(_panes, null, 0, panes);
                if (free < 0) break;
                if (Array.IndexOf(_panes, t) < 0) _panes[free] = t;
            }
            if (_tabs.Count <= panes)
            {
                // Everything fits: follow the order of the tabs.
                for (int i = 0; i < panes; i++) _panes[i] = i < _tabs.Count ? _tabs[i] : null;
                _pane = Math.Max(0, Array.IndexOf(_panes, current ?? _panes[0]));
            }
            var star = new GridLength(1, GridUnitType.Star); var none = new GridLength(0); var bar = new GridLength(4);
            Host.ColumnDefinitions[0].Width = Host.RowDefinitions[0].Height = star;
            Host.ColumnDefinitions[1].Width = panes > 1 ? bar : none; Host.ColumnDefinitions[2].Width = panes > 1 ? star : none;
            Host.RowDefinitions[1].Height = panes > 2 ? bar : none; Host.RowDefinitions[2].Height = panes > 2 ? star : none;
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            foreach (var t in _tabs)
            {
                int i = Array.IndexOf(_panes, t);
                t.Frame.Visibility = i >= 0 ? Visibility.Visible : Visibility.Hidden;
                if (i >= 0) { Grid.SetColumn(t.Frame, i % 2 * 2); Grid.SetRow(t.Frame, i / 2 * 2); }
                t.Frame.BorderBrush = _layout > 1 && i == _pane ? Ui.Brush("Accent") : Brushes.Transparent;
            }
            Welcome.Visibility = _tabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var b in new[] { Layout1, Layout2, Layout4 }) b.Foreground = Ui.Brush((string)b.Tag == _layout.ToString() ? "Accent" : "Muted");
        }

        private void LayoutClick(object sender, RoutedEventArgs e) => SetLayout(int.Parse((string)((Button)sender).Tag));

        private void SideBySideClick(object sender, RoutedEventArgs e)
        {
            var entry = (TabEntry)((FrameworkElement)sender).DataContext;
            if (_layout == 1)
            {
                var main = _panes[0] == entry ? _tabs.FirstOrDefault(t => t != entry) : _panes[0];
                _panes[0] = main ?? entry; _pane = 0;
                if (main != null) _panes[1] = entry;
                SetLayout(2);
            }
            else if (Array.IndexOf(_panes, entry) < 0) { _pane = (_pane + 1) % _layout; _panes[_pane] = entry; }
            Strip.SelectedItem = entry;
            ApplyLayout();
        }

        // ---- MultiExec ----

        private void MultiClick(object sender, RoutedEventArgs e)
        {
            _multi = !_multi;
            foreach (var t in _tabs) t.MultiMode = _multi;
            ApplyMulti();
        }

        private IEnumerable<TabEntry> MultiTargets => _tabs.Where(t => t.Multi && t.View is TerminalTab && t.View.State == TabState.Connected);

        private void ApplyMulti()
        {
            MultiButton.Foreground = Ui.Brush(_multi ? "Warn" : "Muted");
            MultiBar.Visibility = _multi ? Visibility.Visible : Visibility.Collapsed;
            MultiText.Text = TrF($"MultiExec açık: yazdıklarınız {MultiTargets.Count()} terminale birden gider. Hariç tutmak için sekmedeki işareti kaldırın.");
        }

        private void OnTyped(TerminalTab source, byte[] data)
        {
            if (_macro != null && source == _macroSource) _macro.Append(Encoding.UTF8.GetString(data));
            if (!_multi || !MultiTargets.Any(t => t.View == source)) return;
            foreach (var t in MultiTargets.ToList()) if (t.View != source) ((TerminalTab)t.View).SendInput(data);
        }

        // ---- Status colours ----

        private void PaintDot(string id)
        {
            if (!_dots.TryGetValue(id, out var dots)) return;
            var tabs = _tabs.Where(t => t.View.Session?.Id == id).Select(t => t.View.State).ToList();
            var health = App.Vault.Data.MonitorHosts && _health.TryGetValue(id, out var h) ? h : Health.Unknown;
            // An open tab knows better than the periodic check.
            var state = tabs.Contains(TabState.Connected) ? Health.Up : tabs.Contains(TabState.Connecting) ? Health.Warning
                : health != Health.Unknown ? health : tabs.Contains(TabState.Closed) ? Health.Down : Health.Unknown;
            foreach (var dot in dots) {
            dot.Fill = state switch { Health.Up => Ui.Brush("Ok"), Health.Warning => Ui.Brush("Warn"), Health.Down => Ui.Brush("Danger"), _ => Brushes.Transparent };
            dot.ToolTip = state switch { Health.Up => Tr("Hazır"), Health.Warning => Tr("Uyarı: yavaş yanıt veriyor, bağlanıyor ya da hizmet kapalı"), Health.Down => Tr("Bağlantı yok"), _ => null }; }
        }

        private void ApplyMonitor()
        {
            PaintMonitor();
            bool on = App.Vault.Data.MonitorHosts;
            _monitor.IsEnabled = on;
            if (on) CheckHosts(); else foreach (var id in _dots.Keys) PaintDot(id);
        }

        private void PaintMonitor()
        {
            bool on = App.Vault.Data.MonitorHosts;
            MonitorButton.Foreground = Ui.Brush(on ? "Ok" : "Muted");
            MonitorButton.ToolTip = on ? Tr("Erişim denetimi açık (dakikada bir). Kapatmak için tıklayın.") : Tr("Erişim denetimi: sunucuların yanıt verip vermediğini renkle gösterir");
        }

        private void MonitorClick(object sender, RoutedEventArgs e) { App.Vault.Data.MonitorHosts = !App.Vault.Data.MonitorHosts; App.SaveVault(); ApplyMonitor(); }

        private void BackupClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = BackupButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            void Add(string text, Func<System.Threading.Tasks.Task> act) { var m = new MenuItem { Header = text }; m.Click += async (_, _) => await act(); menu.Items.Add(m); }
            async System.Threading.Tasks.Task Import(bool moba) { if (await BackupActions.Import(moba) is { } f) Changed(f); }
            Add(Tr("Yedek al…"), BackupActions.CreateBackup);
            Add(Tr("Yedekten dön…"), async () => { if (await BackupActions.Restore()) Changed(); });
            Add(Tr("MobaXterm'den içe aktar…"), () => Import(true));
            Add(Tr("mRemoteNG'den içe aktar…"), () => Import(false));
            menu.IsOpen = true;
        }

        private void ThemeClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ThemeButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            foreach (var t in Theme.All)
            {
                var m = new MenuItem { Header = t.Name, InputGestureText = t == Theme.Current ? "✓" : "" };
                m.Click += (_, _) => Theme.Select(t);
                menu.Items.Add(m);
            }
            menu.Items.Add(new Separator());
            var more = new MenuItem { Header = Tr("Ayarlar: yazı tipi, saydamlık, otomatik kilit…") };
            more.Click += (_, _) =>
            {
                if (new AppearanceWindow(ApplyOpacity).ShowDialog() == true)
                {
                    App.SaveVault();
                    foreach (var t in _tabs) { t.View.SetFontSize(App.Vault.Data.FontSize); t.View.SetFont(); }
                }
                ApplyOpacity(App.Vault.Data.Opacity);
            };
            menu.Items.Add(more);
            menu.Items.Add(new Separator());
            foreach (var (id, name) in new[] { ("tr", "Türkçe"), ("en", "English") })
            {
                var m = new MenuItem { Header = "Dil / Language: " + name, InputGestureText = id == Lang.Current ? "✓" : "" };
                m.Click += (_, _) =>
                {
                    try { Lang.Save(App.DataDir, id); }
                    catch (Exception x) when (x is System.IO.IOException || x is UnauthorizedAccessException) { Ui.Error(Tr("Dil kaydedilemedi: ") + x.Message); return; }
                    if (id != Lang.Current) Ui.Info("Dil değişikliği program yeniden açılınca geçerli olur.\nThe language changes the next time the application starts.");
                };
                menu.Items.Add(m);
            }
            menu.IsOpen = true;
        }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr w, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr w, int index, int value);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr w, uint key, byte alpha, uint flags);

        private const int ExStyle = -20, Layered = 0x80000;
        private bool _layered;

        /// <summary>WPF removes the layered style from ordinary windows whenever a style changes; this answers first.</summary>
        private IntPtr KeepLayered(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg != 0x7C || wp.ToInt64() != ExStyle || !_layered) return IntPtr.Zero; // WM_STYLECHANGING
            Marshal.WriteInt32(lp, 4, Marshal.ReadInt32(lp, 4) | Layered);
            handled = true;
            return IntPtr.Zero;
        }

        /// <summary>Window.Opacity needs a borderless window that cannot hold terminals or RDP; the plain Win32 way can.</summary>
        private void ApplyOpacity(int percent)
        {
            _layered = percent < 100;
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle; int style = GetWindowLong(h, ExStyle);
            if (!_layered) { if ((style & Layered) != 0) SetWindowLong(h, ExStyle, style & ~Layered); return; }
            SetWindowLong(h, ExStyle, style | Layered);
            SetLayeredWindowAttributes(h, 0, (byte)(255 * Math.Max(50, percent) / 100), 2);
        }

        // ---- Snippets and macros ----

        private StringBuilder? _macro;
        private TerminalTab? _macroSource;

        private void SnippetClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = SnippetButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, Action act, string key = "") { var m = new MenuItem { Header = text.Replace("_", "__"), InputGestureText = key }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            var all = App.Vault.Data.Snippets;
            void AddAll(string group) { for (int i = 0; i < all.Count; i++) if (all[i].Group == group) { var s = all[i]; Add(s.Name, () => Send(s), i < 9 ? $"Ctrl+Shift+{i + 1}" : ""); } }
            if (sender is string only) { AddAll(only); menu.IsOpen = true; return; }
            AddAll("");
            // The menu style has no nested menus: a group opens a menu of its own.
            foreach (var g in all.Select(x => x.Group).Where(x => x.Length > 0).Distinct()) Add(g + "  ▸", () => Dispatcher.BeginInvoke(new Action(() => SnippetClick(g, e)), DispatcherPriority.Input));
            if (all.Count > 0) menu.Items.Add(new Separator());
            Add(_macro == null ? Tr("Makro kaydet") : Tr("Makro kaydını bitir"), ToggleMacro);
            Add(Tr("Komutları düzenle…"), () => EditSnippets(null));
            menu.IsOpen = true;
        }

        private void EditSnippets(Snippet? start)
        {
            if (_tabs.FirstOrDefault(t => t.View is SnippetsTab) is { } open) { Strip.SelectedItem = open; if (start != null) ((SnippetsTab)open.View).Show(start); }
            else AddTab(new SnippetsTab(Send, start));
        }

        /// <summary>To the active terminal, or to every MultiExec terminal while that is on. From another kind of tab the user picks one.</summary>
        private void Send(Snippet s)
        {
            var connected = _tabs.Where(t => t.View is TerminalTab && t.View.State == TabState.Connected).ToList();
            if (connected.Count == 0) { Ui.Info(Tr("Bağlı bir terminal yok. Önce cihaza bağlanın.")); return; }
            if (_multi) { Type(MultiTargets.Select(t => (TerminalTab)t.View).ToList()); return; }
            if (Strip.SelectedItem is TabEntry { View: TerminalTab active } && active.State == TabState.Connected) { Type(new List<TerminalTab> { active }); return; }
            var menu = new ContextMenu { PlacementTarget = SnippetButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var t in connected) { var m = new MenuItem { Header = t.View.Title.Replace("_", "__") }; m.Click += (_, _) => Type(new List<TerminalTab> { (TerminalTab)t.View }); menu.Items.Add(m); }
            menu.IsOpen = true;

            async void Type(List<TerminalTab> to)
            {
                if (to.Count == 0) return;
                if (FieldPrompt.Fill(s) is not { } text) return;
                var lines = TerminalSender.Lines(text, s.Run);
                int sent = await TerminalSender.SendAsync(lines, to, _ => { }, default);
                if (sent < lines.Count) Ui.Error(TrF($"Bağlantı koptu; {sent} / {lines.Count} satır gönderildi."));
            }
        }

        private void ToggleMacro()
        {
            if (_macro == null)
            {
                if (Strip.SelectedItem is not TabEntry { View: TerminalTab { State: TabState.Connected } t }) { Ui.Info(Tr("Makro kaydetmek için bağlı bir terminal sekmesinde olun.")); return; }
                if (!Ui.Confirm(TrF($"\"{t.Title}\" terminalinde yazdıklarınız, kaydı bitirene kadar makroya eklenecek. Yazdığınız parolalar da kaydedilir. Başlansın mı?"))) return;
                _macro = new StringBuilder(); _macroSource = t; t.Activated();
            }
            else
            {
                var text = _macro.ToString().Replace("\r", "\n"); _macro = null; _macroSource = null;
                if (text.Length == 0) Ui.Info(Tr("Kayıt sırasında bir şey yazılmadı."));
                else EditSnippets(new Snippet { Name = TrF($"Makro {DateTime.Now:dd.MM HH:mm}"), Text = text, Run = text.EndsWith("\n") });
            }
            SnippetButton.Foreground = Ui.Brush(_macro != null ? "Danger" : "Fg");
            SnippetButton.ToolTip = _macro != null ? Tr("Makro kaydediliyor. Bitirmek için tıklayın.") : Tr("Komutlar ve makrolar");
        }

        private async void CheckHosts()
        {
            if (_checking) return;
            _checking = true;
            try
            {
                    await NetTools.ForEach(Root.All().Select(App.Vault.Data.Resolve).ToList(), 16, default, async s =>
                {
                    var h = await NetTools.Check(s).ConfigureAwait(false);
                    _ = Dispatcher.BeginInvoke(new Action(() => { _health[s.Id] = h; PaintDot(s.Id); }));
                });
            }
            finally { _checking = false; }
        }

        // ---- Daily configuration backup ----

        private void ShowConfigs()
        {
            if (_tabs.FirstOrDefault(t => t.View is ConfigTab) is { } open) Strip.SelectedItem = open; else AddTab(new ConfigTab((s, store) => AddTab(new ConfigHistoryTab(s, store)), rows => OpenPlan("audit", rows)));
        }

        // ---- Change planning and audit ----

        private PlanTab ShowPlan()
        {
            if (_tabs.FirstOrDefault(t => t.View is PlanTab) is { } open) { Strip.SelectedItem = open; return (PlanTab)open.View; }
            var tab = new PlanTab(); AddTab(tab); return tab;
        }

        /// <summary>Opens a module of the planner with the newest stored configurations of these devices.</summary>
        private async void OpenPlan(string module, List<ConfigTab.Row> rows)
        {
            var (configs, problems) = await PlanTab.Read(rows);
            if (problems.Length > 0) Ui.Info(problems);
            if (configs.Count > 0) ShowPlan().Open(module, configs);
        }

        private async void OpenPlan(string module, Session s)
        {
            var store = new ConfigStore(App.Vault, App.ConfigDir);
            var rows = ConfigJob.Rows(await System.Threading.Tasks.Task.Run(store.List), x => x.Id == s.Id);
            if (rows.Count > 0 && rows[0].Versions.Count > 0) { OpenPlan(module, rows); return; }
            if (!Ui.Confirm(TrF($"\"{s.DisplayName}\" için yapılandırma yedeği yok. Önce bir yedek alın, sonra yeniden deneyin.\n\nYapılandırma yedeği sekmesi açılsın mı?"))) return;
            ShowConfigs(); ((ConfigTab)_tabs.First(t => t.View is ConfigTab).View).Find(s.DisplayName);
        }

        private void NoticeCloseClick(object sender, RoutedEventArgs e) => NoticeBar.Visibility = Visibility.Collapsed;
        private void NoticeShowClick(object sender, RoutedEventArgs e) { NoticeBar.Visibility = Visibility.Collapsed; ShowConfigs(); }

        private async void DailyConfigs()
        {
            var data = App.Vault.Data;
            if (ConfigJob.Running || !ConfigJob.Due(DateTime.Now, new DateTime(data.LastConfigRun), data.ConfigHour) || !data.Root.All().Any(s => s.AutoConfig)) return;
            data.LastConfigRun = DateTime.Now.Ticks; App.SaveVault(); // first: a crash must not repeat it all day
            var store = new ConfigStore(App.Vault, App.ConfigDir); string last = "";
            var rows = ConfigJob.Rows(await System.Threading.Tasks.Task.Run(store.List), s => s.AutoConfig);
            var stop = _dailyStop = new System.Threading.CancellationTokenSource(); // a job also cancels it by itself
            var job = new ConfigJob(store, stop, t => last = t);
            await job.RunAsync(rows);
            if (!IsLoaded) return;
            static string Names(List<ConfigTab.Row> r) => string.Join(", ", r.Take(5).Select(x => x.Name)) + (r.Count > 5 ? " …" : "");
            var text = last + (job.Changed.Count > 0 ? "  ·  " + Tr("Değişen: ") + Names(job.Changed) : "") + (job.Failed.Count > 0 ? "  ·  " + Tr("Alınamayan: ") + Names(job.Failed) : "");
            data.LastConfigResult = $"{DateTime.Now:dd.MM.yyyy HH:mm}  ·  {text}"; App.SaveVault();
            // Nothing new and nothing wrong is not worth interrupting for.
            if (job.Changed.Count + job.Failed.Count > 0) { NoticeText.Text = Tr("Günlük yapılandırma yedeği: ") + text; NoticeBar.Visibility = Visibility.Visible; }
            foreach (var t in _tabs) if (t.View is ConfigTab c) c.Reload();
        }

        // ---- Tools ----

        private void EditorClick(object sender, RoutedEventArgs e) => NewEditor();
        private void NewEditor() => AddTab(new EditorTab(() => _tabs.Select(t => t.View).OfType<TerminalTab>(), NewEditor));

        private void ToolsClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ToolsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            void Add(string text, Func<TabView> tab) { var m = new MenuItem { Header = text }; m.Click += (_, _) => AddTab(tab()); menu.Items.Add(m); }
            var configs = new MenuItem { Header = Tr("Yapılandırma yedeği") };
            configs.Click += (_, _) => ShowConfigs();
            menu.Items.Add(configs);
            var plan = new MenuItem { Header = Tr("Değişiklik planlama ve denetim") };
            plan.Click += (_, _) => ShowPlan();
            menu.Items.Add(plan);
            Add(Tr("Açık portları listele"), () => new OpenPortsTab());
            Add(Tr("Ağ tarayıcı"), () => new NetworkScanTab(h => AddTab(new PortScanTab(h)), NewSession, OpenFound));
            Add(Tr("Port tarayıcı"), () => new PortScanTab());
            var servers = new MenuItem { Header = Tr("TFTP / FTP sunucusu") };
            servers.Click += (_, _) => { if (_tabs.FirstOrDefault(t => t.View is ServersTab) is { } open) Strip.SelectedItem = open; else AddTab(new ServersTab()); };
            menu.Items.Add(servers);
            menu.IsOpen = true;
        }

        private void CloseTab(TabEntry t)
        {
            if (t.View.CloseWarning is { } warning && !Ui.Confirm(warning)) return;
            int i = _tabs.IndexOf(t);
            if (i < 0) return;
            bool selected = Strip.SelectedItem == t;
            int pane = Array.IndexOf(_panes, t);
            if (pane >= 0) _panes[pane] = null;
            _tabs.Remove(t); RememberTabs();
            Host.Children.Remove(t.Frame);
            t.View.Dispose();
            if (selected)
                Strip.SelectedItem = _panes.FirstOrDefault(p => p != null) ?? (_tabs.Count > 0 ? _tabs[Math.Min(i, _tabs.Count - 1)] : null);
            if (t.View.Session != null) PaintDot(t.View.Session.Id);
            ApplyLayout(); ApplyMulti();
        }

        private void CloseTabMenuClick(object sender, RoutedEventArgs e) => CloseTab((TabEntry)((FrameworkElement)sender).DataContext);
        private void CloseTabClick(object sender, RoutedEventArgs e) => CloseTab((TabEntry)((FrameworkElement)sender).DataContext);
        private void TabMouseDown(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) CloseTab((TabEntry)((FrameworkElement)sender).DataContext); }

        private void OnShortcut(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Tab && _tabs.Count > 1)
            {
                int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? _tabs.Count - 1 : 1;
                Strip.SelectedIndex = (Strip.SelectedIndex + step) % _tabs.Count;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F4 && Strip.SelectedItem is TabEntry t) CloseTab(t);
            else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.L) LockScreen.Lock();
            // Ctrl+N belongs to the shell (next command) while a terminal has the focus.
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N && !Host.IsKeyboardFocusWithin) NewSession();
            else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key >= Key.D1 && e.Key <= Key.D9 && e.Key - Key.D1 < App.Vault.Data.Snippets.Count) Send(App.Vault.Data.Snippets[e.Key - Key.D1]);
            else return;
            e.Handled = true;
        }

        private void ZoomBy(int step)
        {
            var data = App.Vault.Data;
            data.FontSize = Math.Max(8, Math.Min(32, data.FontSize + step));
            foreach (var t in _tabs) t.View.SetFontSize(data.FontSize);
            _fontSave.Stop(); _fontSave.Start();
        }

        private void QuickKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            var s = QuickConnect.Parse(Quick.Text);
            if (s == null) { Ui.Error(Tr("Adres anlaşılamadı. Örnek: admin@10.0.0.1:22 ya da telnet://10.0.0.2")); return; }
            Quick.Clear();
            // A saved session has the password; a typed user name must match it.
            if (s.Username.Length == 0) OpenFound(s);
            else Open(App.Vault.Data.FindSaved(s) is { } saved && saved.Username == s.Username ? saved : s);
        }

        private void SaveOutputClick(object sender, RoutedEventArgs e)
        {
            if (Strip.SelectedItem is not TabEntry { View: TerminalTab t }) { Ui.Info(Tr("Önce bir terminal sekmesi seçin.")); return; }
            var menu = new ContextMenu { PlacementTarget = SaveButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string text, Action act, string key = "") { var m = new MenuItem { Header = text, InputGestureText = key }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            Add(Tr("Terminal metnini kaydet…"), () => _ = t.SaveTextAsync(), "Ctrl+Shift+S");
            if (t.PlainPath == null) Add(Tr("Günlük dosyasına yazmaya başla…"), t.AskPlain);
            else { Add(Tr("Günlük dosyasını kapat"), t.StopPlain); Add(Tr("Günlük dosyasını klasörde göster"), () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{t.PlainPath}\"")); }
            menu.IsOpen = true;
        }

        private void LogsClick(object sender, RoutedEventArgs e)
        {
            var open = _tabs.FirstOrDefault(t => t.View is LogsTab);
            if (open != null) Strip.SelectedItem = open;
            else AddTab(new LogsTab(l => AddTab(new LogViewTab(l, ZoomBy))));
        }

        private void LockClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            var now = new MenuItem { Header = Tr("Şimdi kilitle"), InputGestureText = "Ctrl+Shift+L" }; now.Click += (_, _) => LockScreen.Lock(); menu.Items.Add(now);
            var change = new MenuItem { Header = Tr("Ana parolayı değiştir") }; change.Click += (_, _) => ChangePassword(); menu.Items.Add(change);
            menu.IsOpen = true;
        }

        // ---- Updates ----

        private void VersionClick(object sender, RoutedEventArgs e)
        {
            var data = App.Vault.Data; var menu = new ContextMenu { PlacementTarget = VersionText, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            void Add(string text, Action act, string mark = "") { var m = new MenuItem { Header = text, InputGestureText = mark }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            Add(Tr("Yeni sürüm var mı?"), () => CheckUpdate(true));
            Add(Tr("Günde bir kez kendiliğinden bak"), () => { data.CheckUpdates = !data.CheckUpdates; App.SaveVault(); }, data.CheckUpdates ? "✓" : "");
            Add(Tr("İndirme sayfasını aç"), OpenDownloads);
            Add(Tr("Kısayollar ve hakkında"), () => AboutWindow.Open());
            menu.IsOpen = true;
        }

        private static void OpenDownloads() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Updates.Page) { UseShellExecute = true });

        private async void CheckUpdate(bool asked)
        {
            try
            {
                var next = await Updates.CheckAsync(Brand.Version);
                App.Vault.Data.LastUpdateCheck = DateTime.UtcNow.Ticks;
                if (next != null) { VersionText.Content = "↑ " + next; VersionText.ToolTip = TrF($"Yeni sürüm var: {next}"); VersionText.Foreground = Ui.Brush("Accent"); }
                if (!asked) return;
                if (next == null) Ui.Info(TrF($"En yeni sürümü kullanıyorsunuz ({Brand.Version})."));
                else if (Ui.Confirm(TrF($"Yeni sürüm var: {next}. İndirme sayfası açılsın mı?"))) OpenDownloads();
            }
            catch (Exception x) { if (asked) Ui.Error(Tr("Güncelleme denetlenemedi: ") + x.Message); }
        }

        private void ChangePassword()
        {
            string title = Tr("Ana parolayı değiştir");
            if (Ui.Prompt(title, Tr("Mevcut ana parola:"), secret: true) is not { } old) return;
            if (Ui.Prompt(title, TrF($"Yeni ana parola (en az {UnlockWindow.MinPassword} karakter):"), secret: true) is not { } next) return;
            if (Ui.Prompt(title, Tr("Yeni ana parola (tekrar):"), secret: true) is not { } again) return;
            if (UnlockWindow.Validate(next, again) is { } problem) { Ui.Error(problem); return; }
            try { App.Vault.ChangePassword(old, next); App.AutomaticBackup(true); MessageBox.Show(Tr("Ana parola değiştirildi."), Brand.Name, MessageBoxButton.OK, MessageBoxImage.Information); }
            catch (Exception ex) { Ui.Error(ex.Message); }
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            int n = _tabs.Count(t => t.View.State == TabState.Connected);
            if (_tabs.FirstOrDefault(t => t.View is EditorTab && t.View.CloseWarning != null) is { } dirty && !Ui.Confirm(dirty.View.CloseWarning!, true)) { e.Cancel = true; return; }
            if (n > 0 && !Ui.Confirm(TrF($"{n} açık bağlantı var. Hepsi kapatılıp çıkılsın mı?"))) { e.Cancel = true; return; }
            _daily.Stop(); _dailyStop.Cancel();
            foreach (var t in _tabs.ToList()) t.View.Dispose();
            _fontSave.Stop(); _monitor.Stop();
            App.SaveVault(); // folder state and font size
        }
    }
}
