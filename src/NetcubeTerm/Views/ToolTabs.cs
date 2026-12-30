using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using NetcubeTerm.Core;
using NetcubeTerm.Net;

namespace NetcubeTerm.Views
{
    /// <summary>Common shape of the network tools: a bar of inputs, a result table and a status line.</summary>
    public abstract class ToolTab : TabView
    {
        protected readonly WrapPanel Bar = new() { Margin = new Thickness(10, 10, 10, 4) };
        protected readonly ListView List = new();
        protected readonly TextBlock Status = new() { Margin = new Thickness(12, 6, 12, 8) };
        private CancellationTokenSource? _cts;
        protected bool Disposed;

        protected ToolTab(string title, string glyph, params (string header, string path, double width)[] columns)
        {
            Title = title; Glyph = glyph; Status.Paint(TextBlock.ForegroundProperty, "Muted");
            var view = new GridView();
            foreach (var (h, p, w) in columns) view.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = new Binding(p) });
            List.View = view;
            var root = new DockPanel();
            DockPanel.SetDock(Bar, Dock.Top); DockPanel.SetDock(Status, Dock.Bottom);
            root.Children.Add(Bar); root.Children.Add(Status); root.Children.Add(List);
            Content = root;
        }

        protected TextBox Input(string label, string value, double width)
        {
            var box = new TextBox { Text = value, Width = width, Margin = new Thickness(0, 0, 10, 6) };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            Bar.Children.Add(new Label { Content = label, Margin = new Thickness(0, 0, 0, 6) }); Bar.Children.Add(box);
            return box;
        }

        protected Button Button(string text, Action act, bool primary = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6) };
            if (primary) { b.Style = (Style)FindResource("Primary"); b.IsDefault = false; }
            b.Click += (_, _) => act();
            Bar.Children.Add(b);
            return b;
        }

        /// <summary>Start button that turns into a stop button while the scan runs.</summary>
        protected void ScanButton(Func<CancellationToken, Task> scan)
        {
            Button b = null!;
            b = Button(Tr("Tara"), async () =>
            {
                if (_cts != null) { _cts.Cancel(); return; }
                var cts = _cts = new CancellationTokenSource();
                b.Content = Tr("Durdur");
                try { await scan(cts.Token); }
                catch (FormatException e) { Status.Text = e.Message; }
                finally { _cts = null; b.Content = Tr("Tara"); }
            }, true);
        }

        public override void Dispose() { Disposed = true; _cts?.Cancel(); }
    }

    public sealed class OpenPortsTab : ToolTab
    {
        private List<NetTools.PortRow> _rows = new();
        private readonly TextBox _filter; private readonly CheckBox _listening = new() { Content = Tr("Yalnızca dinleyenler"), IsChecked = true, Margin = new Thickness(0, 0, 12, 6), VerticalAlignment = VerticalAlignment.Center };

        public OpenPortsTab() : base(Tr("Açık portlar"), "\uE9D9", (Tr("Tür"), "Protocol", 70), (Tr("Yerel adres"), "Local", 190), ("Port", "Port", 70), (Tr("Uzak adres"), "Remote", 210), (Tr("Durum"), "State", 130), ("PID", "Pid", 70), ("Program", "Process", 170))
        {
            _filter = Input(Tr("Ara"), "", 200);
            _filter.TextChanged += (_, _) => Show();
            _listening.Click += (_, _) => Show();
            Bar.Children.Add(_listening);
            Button(Tr("Yenile"), Refresh);
            Loaded += (_, _) => { if (_rows.Count == 0) Refresh(); };
        }

        private async void Refresh() { _rows = await Task.Run(NetTools.OpenPorts); Show(); }
        private void Show()
        {
            var q = _filter.Text.Trim();
            var r = _rows.Where(x => (_listening.IsChecked != true || x.State == Tr("Dinliyor") || x.State == "") &&
                (q.Length == 0 || $"{x.Port} {x.Process} {x.Local} {x.Remote}".IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            List.ItemsSource = r; Status.Text = TrF($"{r.Count} kayıt");
        }
    }

    public sealed class HostRow { public IPAddress Address = null!; public string Ip => Address.ToString(); public string Name { get; set; } = ""; public string Mac { get; set; } = ""; public string Ping { get; set; } = ""; public List<HostService> Services { get; } = new(); }

    /// <summary>One open service of a scanned host; shown as a button when it can be opened.</summary>
    public sealed class HostService
    {
        public HostRow Host = null!; public int Port;
        public string Name => NetTools.ServiceName(Port);
        public Protocol? Protocol => Port switch { 22 => Core.Protocol.Ssh, 23 => Core.Protocol.Telnet, 3389 => Core.Protocol.Rdp, 80 or 443 => Core.Protocol.Browser, _ => null };
        public bool CanOpen => Protocol != null;
        public string Tip => CanOpen ? TrF($"{Host.Ip} adresine {Name} ile bağlan") : "";
        public Session ToSession() => For(Host, Protocol!.Value, Port);

        public static Session For(HostRow h, Protocol p, int port) => new()
        {
            Name = h.Name.Length > 0 ? h.Name : p == Core.Protocol.Browser ? h.Ip : "", Protocol = p,
            Host = p == Core.Protocol.Browser ? $"{(port == 443 ? "https" : "http")}://{h.Ip}/" : h.Ip, Port = p == Core.Protocol.Browser ? 0 : port
        };

        /// <summary>What a double click opens: management access before web pages.</summary>
        public static HostService? Best(HostRow h) => new[] { 3389, 22, 23, 443, 80 }.Select(p => h.Services.FirstOrDefault(s => s.Port == p)).FirstOrDefault(s => s != null);
    }

    public sealed class NetworkScanTab : ToolTab
    {
        private static readonly int[] Ports = { 22, 23, 80, 443, 3389, 8291 };

        private const string ServiceTemplate = @"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
            <ItemsControl ItemsSource='{Binding Services}'><ItemsControl.ItemsPanel><ItemsPanelTemplate><StackPanel Orientation='Horizontal'/></ItemsPanelTemplate></ItemsControl.ItemsPanel>
            <ItemsControl.ItemTemplate><DataTemplate><Button Content='{Binding Name}' IsEnabled='{Binding CanOpen}' ToolTip='{Binding Tip}' Padding='8,1' Margin='0,0,5,0' FontSize='12'/></DataTemplate></ItemsControl.ItemTemplate></ItemsControl></DataTemplate>";

        public NetworkScanTab(Action<string> scanPorts, Action<Session> addSession, Action<Session> open) : base(Tr("Ağ tarayıcı"), "\uE701", (Tr("IP adresi"), "Ip", 140), (Tr("Ad"), "Name", 230), ("MAC", "Mac", 150), ("Ping", "Ping", 80))
        {
            ((GridView)List.View).Columns.Add(new GridViewColumn { Header = Tr("Bağlan"), Width = 330, CellTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse(ServiceTemplate) });
            List.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
            { if ((e.OriginalSource as FrameworkElement)?.DataContext is HostService { CanOpen: true } s) open(s.ToSession()); }));
            List.MouseDoubleClick += (_, e) =>
            {
                if (e.ChangedButton != System.Windows.Input.MouseButton.Left || (e.OriginalSource as FrameworkElement)?.DataContext is not HostRow r) return;
                if (HostService.Best(r) is { } s) open(s.ToSession()); else ShowMenu(r);
            };
            List.PreviewMouseRightButtonUp += (_, e) =>
            {
                var r = (e.OriginalSource as FrameworkElement)?.DataContext switch { HostRow h => h, HostService s => s.Host, _ => null };
                if (r != null) { List.SelectedItem = r; ShowMenu(r); e.Handled = true; }
            };
            void ShowMenu(HostRow r)
            {
                var menu = new ContextMenu { PlacementTarget = List, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
                void Item(string text, Action act, int port = 0)
                {
                    // Every protocol is offered: a scan can miss a slow or filtered port. The mark shows what answered.
                    var m = new MenuItem { Header = text, InputGestureText = r.Services.Any(s => s.Port == port) ? Tr("açık") : "" };
                    m.Click += (_, _) => act(); menu.Items.Add(m);
                }
                Item("SSH", () => open(HostService.For(r, Protocol.Ssh, 22)), 22);
                Item("SFTP", () => open(HostService.For(r, Protocol.Sftp, 22)), 22);
                Item("RDP", () => open(HostService.For(r, Protocol.Rdp, 3389)), 3389);
                Item("Telnet", () => open(HostService.For(r, Protocol.Telnet, 23)), 23);
                Item("Web (HTTPS)", () => open(HostService.For(r, Protocol.Browser, 443)), 443);
                Item("Web (HTTP)", () => open(HostService.For(r, Protocol.Browser, 80)), 80);
                Item(Tr("Portlarını tara"), () => scanPorts(r.Ip));
                Item(Tr("Oturum olarak ekle"), () => Add(r));
                Item(Tr("IP adresini kopyala"), () => { try { Clipboard.SetDataObject(r.Ip, true); } catch (System.Runtime.InteropServices.ExternalException) { } });
                menu.IsOpen = true;
            }
            void Add(HostRow r) => addSession(HostService.Best(r)?.ToSession() ?? HostService.For(r, Protocol.Ssh, 22));
            var (ip, prefix, _) = NetTools.LocalAddresses().FirstOrDefault();
            var range = Input(Tr("Ağ / aralık"), ip == null ? "192.168.1.0/24" : Suggest(ip, prefix), 210);
            ScanButton(async ct =>
            {
                var hosts = NetTools.ParseRange(range.Text);
                var proxyMac = new HashSet<string>(); var rows = new ObservableCollection<HostRow>(); List.ItemsSource = rows;
                int done = 0;
                await NetTools.ForEach(hosts, 64, ct, async a =>
                {
                    var ping = await NetTools.PingHost(a.ToString(), 1000).ConfigureAwait(false);
                    var ports = new List<int>();
                    foreach (var r in await Task.WhenAll(Ports.Select(async p => (p, ms: await NetTools.TcpProbe(a.ToString(), p, 800).ConfigureAwait(false)))).ConfigureAwait(false))
                        if (r.ms != null) ports.Add(r.p);
                    HostRow? row = null;
                    if (ping != null || ports.Count > 0)
                    {
                        row = new HostRow { Address = a, Ping = ping == null ? Tr("yanıt yok") : ping + " ms", Mac = NetTools.Mac(a) };
                        foreach (var p in ports) row.Services.Add(new HostService { Host = row, Port = p });
                        var dns = Dns.GetHostEntryAsync(a);
                        if (await Task.WhenAny(dns, Task.Delay(1500)).ConfigureAwait(false) == dns && dns.Status == TaskStatus.RanToCompletion) row.Name = dns.Result.HostName;
                        else _ = dns.ContinueWith(t => t.Exception);
                    }
                    int n = Interlocked.Increment(ref done);
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (row != null) { if (proxyMac.Contains(row.Mac)) row.Mac = "";
                            int i = 0; while (i < rows.Count && NetTools.ToUInt(rows[i].Address) < NetTools.ToUInt(a)) i++; rows.Insert(i, row);
                            // A VPN adapter or router answers for everyone behind it; that is not the device's address.
                            var same = rows.Where(x => x.Mac.Length > 0 && x.Mac == row.Mac).ToList();
                            if (same.Count >= 3) { proxyMac.Add(row.Mac); foreach (var x in same) x.Mac = ""; List.Items.Refresh(); }
                        }
                        Status.Text = TrF($"{n} / {hosts.Count} adres tarandı, {rows.Count} cihaz bulundu");
                    }));
                });
            });
            Button(Tr("Portlarını tara"), () => { if (List.SelectedItem is HostRow r) scanPorts(r.Ip); });
            Button(Tr("Oturum olarak ekle"), () => { if (List.SelectedItem is HostRow r) Add(r); });
            Status.Text = Tr("Bağlanmak için hizmete tıklayın, satıra çift tıklayın ya da sağ tuşu kullanın. Yalnızca yönetme yetkiniz olan ağları tarayın.");
        }

        // Large corporate prefixes would exceed the limit, so start with the local /24.
        private static string Suggest(IPAddress ip, int prefix)
        { prefix = Math.Max(prefix, 24); return NetTools.ToIp(NetTools.ToUInt(ip) & uint.MaxValue << (32 - prefix)) + "/" + prefix; }
    }

    public sealed class PortScanTab : ToolTab
    {
        public sealed class Row { public int Port { get; set; } public string Service { get; set; } = ""; public string Time { get; set; } = ""; }

        public PortScanTab(string host = "") : base(Tr("Port tarayıcı"), "\uE773", (Tr("Açık port"), "Port", 100), (Tr("Hizmet"), "Service", 180), (Tr("Süre"), "Time", 100))
        {
            var target = Input(Tr("Sunucu"), host, 190); var ports = Input(Tr("Portlar"), NetTools.CommonPorts, 330);
            ports.ToolTip = Tr("Örnek: 22,80,8000-8100");
            ScanButton(async ct =>
            {
                var list = NetTools.ParsePorts(ports.Text); var name = target.Text.Trim();
                if (name.Length == 0) throw new FormatException(Tr("Sunucu adresini girin."));
                if (Uri.CheckHostName(name) == UriHostNameType.Unknown) throw new FormatException(Tr("Sunucu adresi geçersiz."));
                var rows = new ObservableCollection<Row>(); List.ItemsSource = rows;
                int done = 0;
                await NetTools.ForEach(list, 100, ct, async p =>
                {
                    var ms = await NetTools.TcpProbe(name, p, 1500).ConfigureAwait(false);
                    int n = Interlocked.Increment(ref done);
                    if (ms == null && n % 50 != 0 && n != list.Count) return;
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (ms != null) { int i = 0; while (i < rows.Count && rows[i].Port < p) i++; rows.Insert(i, new Row { Port = p, Service = NetTools.ServiceName(p), Time = ms + " ms" }); }
                        Status.Text = TrF($"{n} / {list.Count} port tarandı, {rows.Count} açık");
                    }));
                });
            });
            Status.Text = Tr("Yalnızca yönetme yetkiniz olan sistemleri tarayın.");
        }
    }

    public sealed class ServersTab : TabView
    {
        private readonly TextBox _root = new(), _tftpPort = new() { Text = "69", Width = 60 }, _ftpPort = new() { Text = "21", Width = 60 }, _user = new() { Width = 130 }, _pass = new() { Width = 150 };
        private readonly CheckBox _tftpWrite = new() { Content = Tr("Cihazdan dosya almaya izin ver") }, _ftpWrite = new() { Content = Tr("Yazmaya ve silmeye izin ver") };
        private readonly ComboBox _bind = new() { MinWidth = 260 };
        private readonly ListBox _log = new ListBox { BorderThickness = new Thickness(0), Margin = new Thickness(10, 0, 10, 10) }.Paint(BackgroundProperty, "Bg").Paint(ForegroundProperty, "Fg");
        private readonly Button _tftpButton = new() { MinWidth = 90 }, _ftpButton = new() { MinWidth = 90 };
        private TftpServer? _tftp; private FtpServer? _ftp;
        private bool _disposed;

        public ServersTab()
        {
            Title = Tr("TFTP / FTP sunucusu"); Glyph = "\uE968";
            var d = App.Vault.Data;
            _root.Text = d.ServerRoot.Length > 0 ? d.ServerRoot : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Brand.Folder);
            if (d.FtpPassword.Length == 0) d.FtpPassword = BitConverter.ToString(CryptoBox.Random(5)).Replace("-", "").ToLowerInvariant();
            _user.Text = d.FtpUser; _pass.Text = d.FtpPassword;
            _bind.Items.Add(new ComboBoxItem { Content = Tr("Tüm ağ bağdaştırıcıları"), Tag = IPAddress.Any, IsSelected = true });
            foreach (var (ip, _, name) in NetTools.LocalAddresses()) _bind.Items.Add(new ComboBoxItem { Content = $"{ip}  ({name})", Tag = ip });

            var pick = new Button { Content = Tr("Seç…"), Margin = new Thickness(8, 0, 0, 0) };
            pick.Click += (_, _) =>
            {
                using var f = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = _root.Text };
                if (f.ShowDialog() == System.Windows.Forms.DialogResult.OK) _root.Text = f.SelectedPath;
            };
            _tftpButton.Click += (_, _) => ToggleTftp(); _ftpButton.Click += (_, _) => ToggleFtp();
            var top = new StackPanel { Margin = new Thickness(14, 12, 14, 8) };
            var folder = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(pick, Dock.Right);
            folder.Children.Add(new Label { Content = Tr("Paylaşılan klasör"), Width = 120 }); folder.Children.Add(pick); folder.Children.Add(_root);
            top.Children.Add(folder);
            top.Children.Add(Row(new Label { Content = Tr("Dinlenecek adres"), Width = 120 }, _bind));
            top.Children.Add(Row(new TextBlock { Text = "TFTP", FontWeight = FontWeights.SemiBold, Width = 50 }, new Label { Content = "Port" }, _tftpPort, _tftpWrite, _tftpButton));
            top.Children.Add(Row(new TextBlock { Text = "FTP", FontWeight = FontWeights.SemiBold, Width = 50 }, new Label { Content = "Port" }, _ftpPort, new Label { Content = Tr("Kullanıcı") }, _user, new Label { Content = Tr("Parola") }, _pass, _ftpWrite, _ftpButton));
            top.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap,  Text = Tr("TFTP'de parola yoktur, FTP ise parolayı şifresiz gönderir; yalnızca güvendiğiniz ağda ve gerektiği sürece açın. Sekme kapanınca sunucular da durur.") }.Paint(TextBlock.ForegroundProperty, "Muted"));
            var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top); root.Children.Add(_log);
            Content = root;
            Update();
        }

        private static WrapPanel Row(params FrameworkElement[] items)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var i in items) { if (i is not Label) i.Margin = new Thickness(0, 0, 14, 0); i.VerticalAlignment = VerticalAlignment.Center; w.Children.Add(i); }
            return w;
        }

        private void Log(string text) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed) return;
            _log.Items.Add($"{DateTime.Now:HH:mm:ss}  {text}");
            if (_log.Items.Count > 1000) _log.Items.RemoveAt(0);
            _log.ScrollIntoView(_log.Items[_log.Items.Count - 1]);
        }));

        private void Start(TextBox portBox, Action<string, IPAddress, int> start)
        {
            if (!int.TryParse(portBox.Text, out var port) || port < 1 || port > 65535) { Ui.Error(Tr("Port geçersiz.")); return; }
            try
            {
                var root = Path.GetFullPath(_root.Text.Trim());
                Directory.CreateDirectory(root);
                start(root, (IPAddress)((ComboBoxItem)_bind.SelectedItem).Tag, port);
                var d = App.Vault.Data; d.ServerRoot = root; d.FtpUser = _user.Text; d.FtpPassword = _pass.Text;
                App.SaveVault();
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse || e.SocketErrorCode == SocketError.AccessDenied)
            { Ui.Error(TrF($"{port} numaralı port başka bir program tarafından kullanılıyor.")); }
            catch (Exception e) { Ui.Error(e.Message); }
            Update();
        }

        private void ToggleTftp()
        {
            if (_tftp != null) { _tftp.Dispose(); _tftp = null; Log(Tr("TFTP sunucusu durduruldu")); Update(); return; }
            Start(_tftpPort, (root, ip, port) => { _tftp = new TftpServer(root, ip, port, _tftpWrite.IsChecked == true, Log); Log(TrF($"TFTP sunucusu {port} portunda çalışıyor")); });
        }

        private void ToggleFtp()
        {
            if (_ftp != null) { _ftp.Dispose(); _ftp = null; Log(Tr("FTP sunucusu durduruldu")); Update(); return; }
            Start(_ftpPort, (root, ip, port) => { _ftp = new FtpServer(root, ip, port, _user.Text, _pass.Text, _ftpWrite.IsChecked == true, Log); Log(TrF($"FTP sunucusu {port} portunda çalışıyor")); });
        }

        private void Update()
        {
            bool t = _tftp != null, f = _ftp != null;
            _tftpButton.Content = t ? Tr("Durdur") : Tr("Başlat"); _ftpButton.Content = f ? Tr("Durdur") : Tr("Başlat");
            System.Windows.Automation.AutomationProperties.SetName(_tftpButton, "TFTP " + _tftpButton.Content); System.Windows.Automation.AutomationProperties.SetName(_ftpButton, "FTP " + _ftpButton.Content);
            _tftpPort.IsEnabled = _tftpWrite.IsEnabled = !t; _ftpPort.IsEnabled = _ftpWrite.IsEnabled = _user.IsEnabled = _pass.IsEnabled = !f; _root.IsEnabled = _bind.IsEnabled = !t && !f;
            State = t || f ? TabState.Connected : TabState.Idle;
        }

        public override string? CloseWarning => State == TabState.Connected ? Tr("Dosya sunucusu çalışıyor. Durdurulup sekme kapatılsın mı?") : null;
        public override void Dispose() { _disposed = true; _tftp?.Dispose(); _ftp?.Dispose(); }
    }
}
