using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    [ComImport, Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IMsTscAxEvents
    {
        [DispId(2)] void OnConnected();
        [DispId(3)] void OnLoginComplete();
        [DispId(4)] void OnDisconnected(int reason);
        [DispId(5)] void OnEnterFullScreenMode();
        [DispId(6)] void OnLeaveFullScreenMode();
        [DispId(10)] void OnFatalError(int code);
        [DispId(22)] void OnLogonError(int code);
        [DispId(12)] void OnRemoteDesktopSizeChange(int width, int height);
    }

    [ComImport, Guid("302D8188-0052-4807-806A-362B628F9AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMsRdpExtendedSettings
    {
        void SetProperty([MarshalAs(UnmanagedType.BStr)] string name, [In] ref object value);
        object GetProperty([MarshalAs(UnmanagedType.BStr)] string name);
    }

    /// <summary>The Windows RDP ActiveX control (mstscax.dll), late bound so no interop assembly has to ship.</summary>
    public sealed class RdpControl : System.Windows.Forms.AxHost
    {
        private ConnectionPointCookie? _cookie;
        public event Action? Connected;
        public event Action<int>? Disconnected;
        public event Action? LogonFailed;
        public event Action<bool>? FullScreenChanged;
        public event Action<int, int>? DesktopResized;

        public RdpControl() : base("8b918b82-7985-4c24-89df-c33ad2bbfbcd") { }
        public dynamic Client => GetOcx();
        public void SetExtended(string name, object value) => ((IMsRdpExtendedSettings)GetOcx()).SetProperty(name, ref value);
        public object GetExtended(string name) => ((IMsRdpExtendedSettings)GetOcx()).GetProperty(name);

        protected override void CreateSink()
        {
            try { _cookie = new ConnectionPointCookie(GetOcx(), new Sink(this), typeof(IMsTscAxEvents)); }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
        }
        protected override void DetachSink() { _cookie?.Disconnect(); _cookie = null; }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public sealed class Sink : IMsTscAxEvents
        {
            private readonly RdpControl _o;
            internal Sink(RdpControl o) => _o = o;
            public void OnConnected() { }
            public void OnLoginComplete() => _o.Connected?.Invoke();
            public void OnDisconnected(int reason) => _o.Disconnected?.Invoke(reason);
            public void OnEnterFullScreenMode() => _o.FullScreenChanged?.Invoke(true);
            public void OnLeaveFullScreenMode() => _o.FullScreenChanged?.Invoke(false);
            public void OnRemoteDesktopSizeChange(int width, int height) => _o.DesktopResized?.Invoke(width, height);
            // Negative codes are progress messages of the logon, not refusals.
            public void OnLogonError(int code) { if (code >= 0) _o.LogonFailed?.Invoke(); }
            public void OnFatalError(int code) => _o.Disconnected?.Invoke(code);
        }
    }

    public sealed class RdpTab : TabView
    {
        private readonly Grid _grid = new();
        private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 520, Margin = new Thickness(0, 0, 0, 14) };
        private readonly StackPanel _overlay = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(600) };
        private WindowsFormsHost? _host;
        private RdpControl? _rdp;
        private readonly Login _login = new();
        private readonly Route _route = new();
        private bool _refused;
        private static readonly string[] Sizes = { "1280x720", "1366x768", "1600x900", "1920x1080", "2560x1440", "3840x2160" };
        private readonly ComboBox _size = new() { Width = 170, Margin = new Thickness(0, 0, 14, 0) }, _scale = new() { Width = 85, Margin = new Thickness(0, 0, 14, 0) };
        private (int w, int h) _actual, _requested;
        private int _actualScale, _attempts;
        private bool _disposed, _fullScreen, _waiting;

        public RdpTab(Session s)
        {
            Session = s; Title = s.DisplayName; Glyph = Ui.Glyph(Protocol.Rdp);
            var retry = new Button { Content = Tr("Yeniden bağlan"), HorizontalAlignment = HorizontalAlignment.Center };
            retry.Click += (_, _) => Connect();
            _overlay.Children.Add(_message); _overlay.Children.Add(retry);
            _overlay.Visibility = Visibility.Collapsed;
            _grid.Children.Add(_overlay);
            Content = BuildBar(s);
            Loaded += OnLoaded;
            _resize.Tick += (_, _) => { _resize.Stop(); UpdateSize(); };
            _grid.SizeChanged += (_, _) => RequestSize();
            // Sizes are not updated while the tab is hidden.
            IsVisibleChanged += (_, _) => RequestSize();
        }

        private DockPanel BuildBar(Session s)
        {
            _size.Items.Add(new ComboBoxItem { Content = Tr("Pencereye uydur"), Tag = "" });
            foreach (var z in Sizes) _size.Items.Add(new ComboBoxItem { Content = z.Replace("x", " × "), Tag = z });
            foreach (var p in new[] { 100, 125, 150, 175, 200, 250 }) _scale.Items.Add(new ComboBoxItem { Content = Percent(p), Tag = p });
            _size.SelectedIndex = Math.Max(0, Array.IndexOf(Sizes, s.RdpSize) + 1);
            foreach (ComboBoxItem i in _scale.Items) if ((int)i.Tag == s.RdpScale) i.IsSelected = true;
            if (_scale.SelectedIndex < 0) _scale.SelectedIndex = 0;
            _size.ToolTip = Tr("Uzak masaüstünün çözünürlüğü"); _scale.ToolTip = Tr("Uzak masaüstünde yazı ve simge boyutu");
            System.Windows.Automation.AutomationProperties.SetName(_size, Tr("Çözünürlük")); System.Windows.Automation.AutomationProperties.SetName(_scale, Tr("Ölçek"));
            _size.SelectionChanged += (_, _) => { Session!.RdpSize = (string)((ComboBoxItem)_size.SelectedItem).Tag; App.SaveVault(); RequestSize(); };
            _scale.SelectionChanged += (_, _) => { Session!.RdpScale = (int)((ComboBoxItem)_scale.SelectedItem).Tag; App.SaveVault(); RequestSize(); };
            var full = new Button { Content = Tr("Tam ekran"), ToolTip = Tr("Çıkmak için üstteki çubuğu ya da Ctrl+Alt+Break tuşlarını kullanın"), Padding = new Thickness(12, 4, 12, 4) };
            full.Click += (_, _) => { if (_rdp != null && State == TabState.Connected) try { _rdp.Client.FullScreen = true; } catch (COMException e) { Ui.Error(Tr("Tam ekrana geçilemedi: ") + e.Message); } };
            var bar = new WrapPanel { Margin = new Thickness(8, 5, 8, 5) };
            foreach (var x in new UIElement[] { new Label { Content = Tr("Çözünürlük") }, _size, new Label { Content = Tr("Ölçek") }, _scale, full }) bar.Children.Add(x);
            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar); root.Children.Add(_grid);
            return root;
        }

        private void OnLoaded(object sender, RoutedEventArgs e) { Loaded -= OnLoaded; Dispatcher.BeginInvoke(new Action(Connect), DispatcherPriority.Background); }

        private async void Connect()
        {
            if (_disposed || State == TabState.Connecting) return;
            Cleanup();
            _overlay.Visibility = Visibility.Collapsed;
            State = TabState.Connecting;
            _refused = false;
            if (_login.Get(Session!) is not { } s) { Fail(Tr("Bağlantı iptal edildi.")); return; }
            try
            {
                var at = await _route.OpenAsync(Session!);
                if (_disposed) return;
                _rdp = new RdpControl { Dock = System.Windows.Forms.DockStyle.Fill };
                var current = _rdp;
                _host = new WindowsFormsHost { Child = _rdp };
                _grid.Children.Add(_host);
                _grid.UpdateLayout();
                // Leave the control's own event before it is torn down.
                _rdp.Connected += () => Dispatcher.BeginInvoke(new Action(() => { if (_rdp == current) { State = TabState.Connected; RequestSize(); if (!_refused) _login.Accepted(); } }));
                // The user may then sign in with something else inside the control, so the entered login must not be stored.
                _rdp.LogonFailed += () => Dispatcher.BeginInvoke(new Action(() => { if (_rdp == current) { _refused = true; _login.Forget(); } }));
                _rdp.FullScreenChanged += on => Dispatcher.BeginInvoke(new Action(() => { if (_rdp == current) { _fullScreen = on; RequestSize(); } }));
                _rdp.DesktopResized += (w, h) => Dispatcher.BeginInvoke(new Action(() => { if (_rdp == current) _actual = (w, h); }));
                _rdp.Disconnected += r => Dispatcher.BeginInvoke(new Action(() => { if (_rdp == current) Ended(r); }));

                var c = _rdp.Client;
                c.Server = at.Host;
                if (s.Username.Length > 0) c.UserName = s.Username;
                if (s.Domain.Length > 0) c.Domain = s.Domain;
                c.ColorDepth = 32;
                _fullScreen = false; _waiting = false;
                _actual = _requested = TargetSize(); _actualScale = Session!.RdpScale;
                c.DesktopWidth = _actual.w;
                c.DesktopHeight = _actual.h;
                ApplyScale();
                c.FullScreenTitle = Title;
                var a = c.AdvancedSettings9;
                a.RDPPort = at.Port;
                a.EnableCredSspSupport = true;
                a.AuthenticationLevel = 2; // warn when the server certificate cannot be verified
                a.SmartSizing = true;
                a.DisplayConnectionBar = true;
                a.RedirectClipboard = s.RdpClipboard;
                a.RedirectDrives = s.RdpDrives;
                if (s.Password.Length > 0) a.ClearTextPassword = s.Password;
                c.Connect();
            }
            catch (Exception e) { if (!_disposed) Fail(e.Message); }
        }

        /// <summary>Applies the wanted size shortly after the last change, so dragging a window edge sends one request.</summary>
        private void RequestSize() { _attempts = 0; _waiting = false; _resize.Stop(); _resize.Interval = TimeSpan.FromMilliseconds(500); _resize.Start(); }

        private (int w, int h) TargetSize()
        {
            int w = _rdp!.ClientSize.Width, h = _rdp.ClientSize.Height;
            if (_fullScreen) { var b = System.Windows.Forms.Screen.FromControl(_rdp).Bounds; w = b.Width; h = b.Height; }
            else if (Session!.RdpSize.Split('x') is { Length: 2 } p && int.TryParse(p[0], out var fw) && int.TryParse(p[1], out var fh)) { w = fw; h = fh; }
            // Limits of the protocol; the width must be even.
            return (Math.Min(8192, Math.Max(640, w)) & ~1, Math.Min(8192, Math.Max(480, h)));
        }

        private static uint DeviceScale(int percent) => percent >= 180 ? 180u : percent >= 140 ? 140u : 100u;

        private void ApplyScale()
        {
            try { _rdp!.SetExtended("DesktopScaleFactor", (uint)Session!.RdpScale); _rdp.SetExtended("DeviceScaleFactor", DeviceScale(Session.RdpScale)); }
            catch (Exception e) when (e is COMException || e is ArgumentException || e is InvalidCastException) { System.Diagnostics.Trace.WriteLine(e); }
        }

        private void UpdateSize()
        {
            if (_rdp == null || State != TabState.Connected || !IsVisible && !_fullScreen) return;
            var want = TargetSize(); int scale = Session!.RdpScale;
            bool sizeOk = Math.Abs(_actual.w - want.w) <= 8 && Math.Abs(_actual.h - want.h) <= 8;
            if (sizeOk && _actualScale == scale) return;
            if (_waiting)
            {
                // Accepted, but the server never changed: it is too old for live resizing.
                _waiting = false;
                if (!sizeOk) ReconnectWith(want);
                return;
            }
            try
            {
                _rdp.Client.UpdateSessionDisplaySettings((uint)want.w, (uint)want.h, (uint)want.w, (uint)want.h, 0u, (uint)scale, DeviceScale(scale));
                _actualScale = scale; _waiting = !sizeOk;
                _resize.Interval = TimeSpan.FromSeconds(4); _resize.Start();
            }
            catch (Exception e) when (e is COMException || e is ArgumentException)
            {
                // The display channel opens a few seconds after logon; until then the call fails.
                if (++_attempts < 6) { _resize.Interval = TimeSpan.FromSeconds(1); _resize.Start(); }
                else { _actualScale = scale; ReconnectWith(want); }
            }
        }

        /// <summary>Same session, new size: the picture drops for a moment, open programs stay.</summary>
        private void ReconnectWith((int w, int h) size)
        {
            if (_requested == size) return; // tried already
            _requested = size;
            ApplyScale();
            try { if ((int)_rdp!.Client.Reconnect((uint)size.w, (uint)size.h) == 0) _actual = size; }
            catch (Exception e) when (e is COMException || e is ArgumentException) { System.Diagnostics.Trace.WriteLine(e); }
        }

        private void Ended(int reason)
        {
            // 2055: wrong user name or password, 2567: no such user.
            if (_refused || reason == 2055 || reason == 2567) _login.Rejected();
            else if (State == TabState.Connecting) _login.Forget();
            string text = "";
            try { var c = _rdp!.Client; text = (string)c.GetErrorDescription((uint)reason, (uint)(int)c.ExtendedDisconnectReason); } catch (Exception) { }
            Fail(string.IsNullOrWhiteSpace(text) ? TrF($"Bağlantı kapandı (kod {reason}).") : text.Trim());
        }

        private void Fail(string text) { Cleanup(); State = TabState.Closed; _message.Text = text; _overlay.Visibility = Visibility.Visible; }

        private void Cleanup()
        {
            var host = _host; var rdp = _rdp;
            _host = null; _rdp = null;
            if (host == null) return;
            try { if (rdp != null && (short)rdp.Client.Connected != 0) rdp.Client.Disconnect(); } catch (Exception) { }
            _grid.Children.Remove(host);
            host.Dispose();
        }

        public override void Activated() => _rdp?.Focus();
        public override void Dispose() { _disposed = true; _resize.Stop(); Cleanup(); _route.Dispose(); }
    }
}
