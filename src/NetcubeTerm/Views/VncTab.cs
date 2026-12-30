using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    public sealed class VncTab : TabView
    {
        private readonly Login _login = new();
        private readonly Route _route = new();
        private readonly Image _image = new() { Focusable = true, FocusVisualStyle = null, SnapsToDevicePixels = true };
        private readonly ScrollViewer _scroll = new() { Focusable = false };
        private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 520, Margin = new Thickness(0, 0, 0, 14) };
        private readonly StackPanel _overlay = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        private readonly Dictionary<Key, uint> _down = new();
        private WriteableBitmap? _bitmap;
        private VncClient? _client;
        private bool _disposed;

        public VncTab(Session s)
        {
            Session = s; Title = s.DisplayName; Glyph = Ui.Glyph(Protocol.Vnc);
            var bar = new WrapPanel { Margin = new Thickness(8, 5, 8, 5) };
            void Add(string text, string tip, Action act) { var b = new Button { Content = text, ToolTip = tip, Focusable = false, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 4, 12, 4) }; b.Click += (_, _) => { act(); _image.Focus(); }; bar.Children.Add(b); }
            if (!s.ViewOnly)
            {
                Add("Ctrl+Alt+Del", Tr("Uzak bilgisayara gönderir"), () => { foreach (var down in new[] { true, false }) foreach (var k in new uint[] { 0xffe3, 0xffe9, 0xffff }) _client?.Key(k, down); });
                Add(Tr("Panoyu gönder"), Tr("Buradaki pano metnini uzak bilgisayarın panosuna koyar"), () => { try { var t = Clipboard.GetText(); if (t.Length > 0) _client?.SendClipboard(t); } catch (System.Runtime.InteropServices.ExternalException) { } });
            }
            var fit = new CheckBox { Content = Tr("Pencereye sığdır"), IsChecked = true, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
            fit.Click += (_, _) => Fit(fit.IsChecked == true);
            bar.Children.Add(fit);
            bar.Children.Add(new TextBlock { Text = App.Vault.Data.Resolve(s).JumpId.Length > 0 ? "" : Tr("VNC şifresizdir; güvenmediğiniz ağlarda atlama sunucusu kullanın."), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) }.Paint(TextBlock.ForegroundProperty, "Muted"));
            var retry = new Button { Content = Tr("Yeniden bağlan"), HorizontalAlignment = HorizontalAlignment.Center }; retry.Click += (_, _) => Connect();
            _overlay.Children.Add(_message); _overlay.Children.Add(retry);
            _scroll.Content = _image; Fit(true);
            var grid = new Grid(); grid.Children.Add(_scroll); grid.Children.Add(_overlay);
            var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar); root.Children.Add(grid);
            Content = root;
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(_image, Tr("Uzak ekran"));
            if (!s.ViewOnly) HookInput();
            bool started = false;
            Loaded += (_, _) => { if (started) return; started = true; Connect(); };
        }

        private void Fit(bool on)
        {
            _image.Stretch = on ? Stretch.Uniform : Stretch.None;
            _scroll.HorizontalScrollBarVisibility = _scroll.VerticalScrollBarVisibility = on ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        }

        private async void Connect()
        {
            if (_disposed || State == TabState.Connecting) return;
            _overlay.Visibility = Visibility.Collapsed; State = TabState.Connecting;
            _client?.Dispose();
            var c = _client = new VncClient();
            try
            {
                var at = await _route.OpenAsync(Session!);
                await Task.Run(() => c.Connect(at.Host, at.Port, () => Dispatcher.Invoke(() => _login.Get(Session!)?.Password)));
                if (_disposed) { c.Dispose(); return; }
                _login.Accepted();
                c.Resized += () => Dispatcher.Invoke(() => Reset(c));
                c.Updated += (x, y, w, h) => Dispatcher.BeginInvoke(new Action(() => Draw(c, x, y, w, h)), System.Windows.Threading.DispatcherPriority.Render);
                c.ClipboardText += t => Dispatcher.BeginInvoke(new Action(() => { if (IsKeyboardFocusWithin && t.Length > 0) try { Clipboard.SetDataObject(t, true); } catch (System.Runtime.InteropServices.ExternalException) { } }));
                c.Closed += r => Dispatcher.BeginInvoke(new Action(() => { if (_client == c) Fail(_route.Error ?? r); }));
                Reset(c); State = TabState.Connected;
                c.Start(); _image.Focus();
            }
            catch (Exception e)
            {
                c.Dispose();
                if (_disposed) return;
                while (e is AggregateException && e.InnerException != null) e = e.InnerException;
                if (e is VncAuthException) _login.Rejected();
                Fail(_route.Error ?? e.Message);
            }
        }

        private void Fail(string text)
        {
            if (_disposed) return;
            _client?.Dispose(); _client = null; _down.Clear();
            State = TabState.Closed; _message.Text = text; _overlay.Visibility = Visibility.Visible; _image.Source = null;
        }

        private void Reset(VncClient c) { if (_client == c) _image.Source = _bitmap = new WriteableBitmap(c.Width, c.Height, 96, 96, PixelFormats.Bgr32, null); }

        private void Draw(VncClient c, int x, int y, int w, int h)
        {
            if (_client != c || _bitmap == null) return;
            lock (c.FrameLock)
                if (_bitmap.PixelWidth == c.Width && _bitmap.PixelHeight == c.Height && x + w <= c.Width && y + h <= c.Height)
                    _bitmap.WritePixels(new Int32Rect(x, y, w, h), c.Frame, c.Width * 4, x, y);
            c.RequestUpdate(true); // only now, so a slow computer is not flooded
        }

        // ---- Input ----

        private void HookInput()
        {
            void Mouse(MouseEventArgs e, int wheel = 0)
            {
                if (_client is not { } c || _bitmap == null || _image.ActualWidth < 1) return;
                var p = e.GetPosition(_image);
                int x = Math.Max(0, Math.Min(c.Width - 1, (int)(p.X * c.Width / _image.ActualWidth))), y = Math.Max(0, Math.Min(c.Height - 1, (int)(p.Y * c.Height / _image.ActualHeight)));
                int buttons = (e.LeftButton == MouseButtonState.Pressed ? 1 : 0) | (e.MiddleButton == MouseButtonState.Pressed ? 2 : 0) | (e.RightButton == MouseButtonState.Pressed ? 4 : 0);
                if (wheel != 0) c.Pointer(x, y, buttons | (wheel > 0 ? 8 : 16));
                c.Pointer(x, y, buttons);
            }
            _image.MouseMove += (_, e) => Mouse(e);
            _image.MouseDown += (_, e) => { _image.Focus(); _image.CaptureMouse(); Mouse(e); e.Handled = true; };
            _image.MouseUp += (_, e) => { Mouse(e); if (e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed && e.MiddleButton != MouseButtonState.Pressed) _image.ReleaseMouseCapture(); e.Handled = true; };
            _image.PreviewMouseWheel += (_, e) => { Mouse(e, e.Delta); e.Handled = true; };
            _image.KeyDown += (_, e) =>
            {
                var key = Real(e);
                if (key == Key.RightAlt && _down.TryGetValue(Key.LeftCtrl, out var ctrl) && InputLanguageHasAltGr) { _client?.Key(ctrl, false); _down.Remove(Key.LeftCtrl); e.Handled = true; return; }
                if (Symbol(key) is not { } sym) return; // text arrives as TextInput
                _down[key] = sym; _client?.Key(sym, true); e.Handled = true;
            };
            _image.KeyUp += (_, e) => { var key = Real(e); if (_down.TryGetValue(key, out var sym)) { _down.Remove(key); _client?.Key(sym, false); e.Handled = true; } };
            _image.TextInput += (_, e) =>
            {
                for (int i = 0; i < e.Text.Length; i++)
                {
                    int ch = char.IsSurrogatePair(e.Text, i) ? char.ConvertToUtf32(e.Text, i++) : e.Text[i];
                    if (ch < 32) continue;
                    var sym = VncClient.Keysym(ch); _client?.Key(sym, true); _client?.Key(sym, false);
                }
                e.Handled = true;
            };
            // Keys released elsewhere would stay down on the remote side.
            _image.LostKeyboardFocus += (_, _) => { foreach (var sym in _down.Values) _client?.Key(sym, false); _down.Clear(); };
        }

        /// <summary>Windows reports AltGr as Ctrl+Alt; both keys held together with Right Alt means AltGr.</summary>
        private static bool InputLanguageHasAltGr => Keyboard.IsKeyDown(Key.LeftCtrl) && Keyboard.IsKeyDown(Key.RightAlt);
        private static Key Real(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;

        private uint? Symbol(Key k)
        {
            if (k >= Key.F1 && k <= Key.F12) return 0xffbeu + (uint)(k - Key.F1);
            bool command = _down.ContainsKey(Key.LeftCtrl) || _down.ContainsKey(Key.RightCtrl) || _down.ContainsKey(Key.LeftAlt) || _down.ContainsKey(Key.LWin) || _down.ContainsKey(Key.RWin);
            if (command && k >= Key.A && k <= Key.Z) return 'a' + (uint)(k - Key.A);
            if (command && k >= Key.D0 && k <= Key.D9) return '0' + (uint)(k - Key.D0);
            return k switch
            {
                Key.Back => 0xff08, Key.Tab => 0xff09, Key.Enter => 0xff0d, Key.Escape => 0xff1b, Key.Delete => 0xffff, Key.Home => 0xff50, Key.Left => 0xff51, Key.Up => 0xff52,
                Key.Right => 0xff53, Key.Down => 0xff54, Key.PageUp => 0xff55, Key.PageDown => 0xff56, Key.End => 0xff57, Key.Insert => 0xff63, Key.Pause => 0xff13, Key.PrintScreen => 0xff61,
                Key.LeftShift => 0xffe1, Key.RightShift => 0xffe2, Key.LeftCtrl => 0xffe3, Key.RightCtrl => 0xffe4, Key.LeftAlt => 0xffe9, Key.LWin => 0xffeb, Key.RWin => 0xffec, Key.Apps => 0xff67,
                Key.Space when command => 0x20, _ => null
            };
        }

        public override void Activated() => _image.Focus();
        public override void Dispose() { _disposed = true; _client?.Dispose(); _client = null; _route.Dispose(); }
    }
}
