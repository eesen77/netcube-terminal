using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>Web page in a tab, for device management pages. Private mode: no cookies or passwords stay on disk.</summary>
    public sealed class BrowserTab : TabView
    {
        private readonly WebView2 _web = new();
        private readonly TextBox _url = new() { Margin = new Thickness(6, 0, 0, 0) };
        private bool _disposed;

        public BrowserTab(Session s)
        {
            Session = s; Title = s.DisplayName; Glyph = Ui.Glyph(Protocol.Browser);
            _url.Text = s.Host;
            var bar = new DockPanel { Margin = new Thickness(8) };
            foreach (var (glyph, tip, act) in new (string, string, Action)[] { ("\uE72B", Tr("Geri"), () => _web.GoBack()), ("\uE72A", Tr("İleri"), () => _web.GoForward()), ("\uE72C", Tr("Yenile"), () => _web.Reload()) })
            {
                var b = new Button { Content = glyph, ToolTip = tip, Style = (Style)FindResource("IconButton") };
                b.Click += (_, _) => { if (_web.CoreWebView2 != null) act(); };
                bar.Children.Add(b);
            }
            bar.Children.Add(_url);
            _url.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(_url.Text.Trim()); };
            var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar); root.Children.Add(_web);
            Content = root;
            Loaded += Start;
        }

        private async void Start(object sender, RoutedEventArgs e)
        {
            Loaded -= Start;
            State = TabState.Connecting;
            try
            {
                var env = await TerminalView.SharedEnvironment();
                var options = env.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                await _web.EnsureCoreWebView2Async(env, options);
                if (_disposed) return;
                var core = _web.CoreWebView2;
                core.Settings.IsPasswordAutosaveEnabled = core.Settings.IsGeneralAutofillEnabled = false;
                core.SourceChanged += (_, _) => _url.Text = core.Source;
                core.NewWindowRequested += (_, a) => { a.Handled = true; core.Navigate(a.Uri); };
                core.NavigationCompleted += (_, a) => State = a.IsSuccess ? TabState.Connected : TabState.Closed;
                Go(Session!.Host);
            }
            catch (Exception ex) { if (!_disposed) { State = TabState.Closed; Ui.Error(Tr("Tarayıcı açılamadı: ") + ex.Message); } }
        }

        private void Go(string url)
        {
            if (!url.Contains("://")) url = "https://" + url;
            if (_web.CoreWebView2 != null && Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")) _web.CoreWebView2.Navigate(u.AbsoluteUri);
        }

        public override string? CloseWarning => null;
        public override void Activated() => _web.Focus();
        public override void Dispose() { _disposed = true; _web.Dispose(); }
    }
}
