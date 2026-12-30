using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NetcubeTerm.Views
{
    /// <summary>xterm.js in WebView2. Write may be called from any thread and blocks when the page falls behind.</summary>
    public sealed class TerminalView : UserControl, IDisposable
    {
        private const string Origin = "https://terminal.netcube.invalid/";
        private const int MaxQueued = 2 * 1024 * 1024, MaxBatch = 256 * 1024;
        private static Task<CoreWebView2Environment>? _environment;
        private static bool _loaderSet;

        private readonly WebView2 _web = new() { DefaultBackgroundColor = System.Drawing.Color.Black };
        private readonly bool _log;
        private readonly object _lock = new();
        private readonly Queue<(int cols, int rows, byte[]? data)> _queue = new();
        private int _queuedBytes;
        private bool _inFlight, _ready, _disposed;

        public int Cols { get; private set; } = 80;
        public int Rows { get; private set; } = 24;

        public event Action? Ready;
        /// <summary>Data to send, and whether the user typed it (false for automatic terminal replies).</summary>
        public event Action<byte[], bool>? Input;
        public event Action<int, int>? Resized;
        public event Action<int>? Zoom;
        public event Action? Break;
        public event Action? SaveRequested;
        private TaskCompletionSource<string>? _text;

        public TerminalView(bool log = false)
        {
            _log = log;
            Content = _web;
            Loaded += OnFirstLoaded;
            Theme.Changed += OnTheme;
        }

        // Background tabs must keep draining output at full speed, hence the switches.
        internal static Task<CoreWebView2Environment> SharedEnvironment() => _environment ??= CreateEnvironment();

        private static Task<CoreWebView2Environment> CreateEnvironment()
        {
            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Folder);
            // Allowed only once per process, also when creating the environment failed and is tried again.
            if (!_loaderSet) { CoreWebView2Environment.SetLoaderDllFolderPath(Embedded.NativeFolder(local)); _loaderSet = true; }
            var profile = Path.Combine(local, "WebView2");
#if DEBUG
            if (Environment.GetEnvironmentVariable("NETCUBETERM_BROWSER_ARGS") != null) profile += "-test"; // other arguments cannot share a folder in use
#endif
            return CoreWebView2Environment.CreateAsync(null, profile,
            new CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows"
#if DEBUG
                + " " + Environment.GetEnvironmentVariable("NETCUBETERM_BROWSER_ARGS") // UI tests
#endif
            ));
        }

        private static readonly Dictionary<string, string> Mime = new() { [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8" };

        /// <summary>Answers every request of a built-in page from the exe; nothing reaches the network.</summary>
        internal static void Serve(CoreWebView2 core, string origin, string folder, string headers = "", Func<string, byte[]?>? made = null)
        {
            core.AddWebResourceRequestedFilter(origin + "*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, a) =>
            {
                var name = Path.GetFileName(new Uri(a.Request.Uri).AbsolutePath);
                var bytes = Mime.TryGetValue(Path.GetExtension(name), out var type) ? made?.Invoke(name) ?? Embedded.Read(folder + "/" + name) : null;
                a.Response = bytes == null ? core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
                    : core.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", $"Content-Type: {type}\r\nCache-Control: no-store{headers}");
            };
        }

        private async void OnFirstLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnFirstLoaded;
            try
            {
                await _web.EnsureCoreWebView2Async(await SharedEnvironment());
                if (_disposed) return;
            }
            catch (Exception ex)
            {
                _environment = null;
                if (_disposed) return;
                Content = new TextBlock { Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap,
                    Text = Tr("Terminal bileşeni açılamadı. Microsoft Edge WebView2 Runtime kurulu olmalı.\n\n") + ex.Message };
                return;
            }
            var core = _web.CoreWebView2;
            var set = core.Settings;
            set.AreDefaultContextMenusEnabled = set.AreDevToolsEnabled = set.AreBrowserAcceleratorKeysEnabled = set.IsZoomControlEnabled = set.IsStatusBarEnabled = false;
            set.IsGeneralAutofillEnabled = set.IsPasswordAutosaveEnabled = set.AreHostObjectsAllowed = false;
            Serve(core, Origin, "terminal");
            core.NavigationStarting += (_, a) => { if (!a.Uri.StartsWith(Origin, StringComparison.Ordinal)) a.Cancel = true; };
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.WebMessageReceived += OnMessage;
            core.Navigate($"{Origin}index.html?theme={Theme.Current.Terminal}&font={App.Vault.Data.FontSize}&family={Uri.EscapeDataString(App.Vault.Data.FontFamily)}&lines={App.Vault.Data.Scrollback}&find={Uri.EscapeDataString(string.Join("|", Tr("Ara…"), Tr("Düzenli ifade (regex)"), Tr("Büyük/küçük harf ayrımı")))}{(_log ? "&log=1" : "")}{(App.Vault.Data.Highlight ? "&hl=1" : "")}");
        }

        private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            var m = e.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(m)) return;
            var body = m.Substring(1);
            switch (m[0])
            {
                case 'a': lock (_lock) _inFlight = false; Pump(); break;
                case 'i': Input?.Invoke(Encoding.UTF8.GetBytes(body), true); break;
                case 'n': Input?.Invoke(Encoding.UTF8.GetBytes(body), false); break;
                case 'b': Input?.Invoke(Encoding.GetEncoding(28591).GetBytes(body), false); break;
                case 'r':
                    var p = body.Split(',');
                    Cols = int.Parse(p[0]); Rows = int.Parse(p[1]);
                    if (!_ready) { _ready = true; Ready?.Invoke(); Pump(); }
                    else Resized?.Invoke(Cols, Rows);
                    break;
                case 'c': if (body.Length > 0) try { Clipboard.SetDataObject(body, true); } catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ } break;
                case 'v': Paste(); break;
                case 'S': SaveRequested?.Invoke(); break;
                case 'x': _text?.TrySetResult(body); _text = null; break;
                case 'k': Break?.Invoke(); break;
                case 'z': Zoom?.Invoke(body == "1" ? 1 : -1); break;
                case 'l':
                    if (Uri.TryCreate(body, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
                        Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
                    break;
            }
        }

        private void Paste()
        {
            string text;
            try { text = Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException) { return; }
            if (text.Length == 0) return;
            int lines = text.TrimEnd('\r', '\n').Split('\n').Length;
            if (lines > 1 && !Ui.Confirm(TrF($"{lines} satır yapıştırılacak. Satırlar komut olarak çalışabilir. Devam edilsin mi?"))) return;
            Post("p" + text);
            FocusTerminal();
        }

        public void Write(byte[] data)
        {
            lock (_lock)
            {
                while (_queuedBytes > MaxQueued && !_disposed && !Dispatcher.CheckAccess()) Monitor.Wait(_lock, 1000);
                if (_disposed) return;
                _queue.Enqueue((0, 0, data)); _queuedBytes += data.Length;
                if (_inFlight) return;
            }
            Dispatcher.BeginInvoke(new Action(Pump));
        }

        public void Write(string text) => Write(Encoding.UTF8.GetBytes(text));

        /// <summary>Sets the grid size in order with written data (log playback).</summary>
        public void SetSize(int cols, int rows)
        {
            lock (_lock) { if (_disposed) return; _queue.Enqueue((cols, rows, null)); if (_inFlight) return; }
            Dispatcher.BeginInvoke(new Action(Pump));
        }

        private void Pump()
        {
            string message;
            lock (_lock)
            {
                if (!_ready || _inFlight || _disposed || _queue.Count == 0) return;
                if (_queue.Peek().data == null) { var s = _queue.Dequeue(); message = $"s{s.cols},{s.rows}"; }
                else
                {
                    using var ms = new MemoryStream();
                    while (_queue.Count > 0 && _queue.Peek().data is { } d && (ms.Length == 0 || ms.Length + d.Length <= MaxBatch))
                    { ms.Write(d, 0, d.Length); _queue.Dequeue(); }
                    _queuedBytes -= (int)ms.Length;
                    message = "d" + Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length);
                }
                _inFlight = true;
                Monitor.PulseAll(_lock);
            }
            Post(message);
        }

        private void Post(string m) { if (_ready && !_disposed) _web.CoreWebView2.PostWebMessageAsString(m); }
        /// <summary>Everything the terminal still holds, history included; null when it does not answer.</summary>
        public async Task<string?> GetTextAsync()
        {
            if (!_ready || _disposed) return null;
            var t = _text ??= new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post("x");
            return await Task.WhenAny(t.Task, Task.Delay(15000)) == t.Task ? t.Task.Result : null;
        }

        private void OnTheme() => Post("t" + Theme.Current.Terminal);
        public void SetFont() { Post("F" + App.Vault.Data.FontFamily); Post("h" + App.Vault.Data.Scrollback); Post(App.Vault.Data.Highlight ? "H1" : "H0"); }
        public void SetFontSize(int px) => Post("f" + px);
        public void FocusTerminal() { _web.Focus(); Post("g"); }

        public void Dispose()
        {
            lock (_lock) { if (_disposed) return; _disposed = true; _queue.Clear(); Monitor.PulseAll(_lock); }
            Theme.Changed -= OnTheme;
            _web.Dispose();
        }
    }
}
