using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    [DataContract] public sealed class PlanConfig { [DataMember] public string name = "", text = ""; }

    /// <summary>
    /// Change planning and configuration audit (formerly the separate NetCube Intent). The page works on text only:
    /// it never connects to a device and has no network access.
    /// </summary>
    public sealed class PlanTab : TabView
    {
        [DataContract] private sealed class Item { [DataMember] public string id = "", json = ""; }
        [DataContract] private sealed class Look { [DataMember] public bool dark; [DataMember] public Dictionary<string, string> vars = new(); }
        [DataContract] private sealed class Boot { [DataMember] public string lang = ""; [DataMember] public Look theme = new(); [DataMember] public List<Item> items = new(); }
        [DataContract] private sealed class Message { [DataMember] public string type = "", module = "", card = ""; [DataMember] public List<PlanConfig> configs = new(); [DataMember] public Look? theme; }

        private const string Origin = "https://plan.netcube.invalid/";
        private const string Policy = "\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; form-action 'none'; base-uri 'none'";
        public const int MaxDevices = 6;

        private readonly WebView2 _web = new();
        private readonly PlanStore _store = new(App.Vault, App.PlanDir);
        private Message? _waiting;
        private bool _ready, _disposed;

        public PlanTab()
        {
            Title = Tr("Değişiklik planlama ve denetim"); Glyph = "\uE9F9";
            Content = _web; Loaded += Start;
        }

        private async void Start(object sender, RoutedEventArgs e)
        {
            Loaded -= Start;
            try
            {
                await Task.Run(_store.Load);
                var env = await TerminalView.SharedEnvironment();
                var options = env.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                await _web.EnsureCoreWebView2Async(env, options);
                if (_disposed) return;
                var core = _web.CoreWebView2; var set = core.Settings;
                set.AreDevToolsEnabled = set.AreBrowserAcceleratorKeysEnabled = set.IsStatusBarEnabled = set.AreDefaultScriptDialogsEnabled = false;
                set.IsGeneralAutofillEnabled = set.IsPasswordAutosaveEnabled = set.AreHostObjectsAllowed = false;
                TerminalView.Serve(core, Origin, "intent", Policy, name => name == "boot.js" ? BootScript() : null);
                core.NavigationStarting += (_, a) => { if (!a.Uri.StartsWith(Origin, StringComparison.Ordinal)) a.Cancel = true; else _ready = false; };
                core.NewWindowRequested += (_, a) => a.Handled = true;
                core.WebMessageReceived += OnMessage;
                core.ScriptDialogOpening += (_, a) => Later(a.GetDeferral(), () => { if (Ui.Confirm(a.Message, true)) a.Accept(); });
                core.DownloadStarting += (_, a) => { a.Handled = true; Later(a.GetDeferral(), () => Save(a)); };
                core.Navigate(Origin + "index.html");
            }
            catch (Exception x) { if (!_disposed) Ui.Error(Tr("Planlama sayfası açılamadı: ") + x.Message); }
        }

        /// <summary>A dialog may not run inside an event of the browser.</summary>
        private void Later(CoreWebView2Deferral deferral, Action act) =>
            Dispatcher.BeginInvoke(new Action(() => { try { if (!_disposed) act(); } finally { deferral.Complete(); } }));

        private static void Save(CoreWebView2DownloadStartingEventArgs a)
        {
            var name = Path.GetFileName(a.ResultFilePath); var ext = Path.GetExtension(name);
            var d = new Microsoft.Win32.SaveFileDialog { FileName = name, DefaultExt = ext, Filter = $"*{ext}|*{ext}" };
            if (d.ShowDialog() == true) a.ResultFilePath = d.FileName; else a.Cancel = true;
        }

        private byte[] BootScript() => Encoding.UTF8.GetBytes("window.NETCUBE_HOST=" + Json(new Boot { lang = Lang.Current, theme = Colors(), items = _store.Items.Select(i => new Item { id = i.Key, json = i.Value }).ToList() }) + ";");

        private static string Json<T>(T value)
        {
            using var ms = new MemoryStream();
            new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).WriteObject(ms, value);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static Look Colors()
        {
            static string C(string key) { var c = ((SolidColorBrush)Ui.Brush(key)).Color; return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
            return new Look
            {
                dark = Theme.Current.Dark,
                vars = new()
                {
                    ["bg"] = C("Bg"), ["surface"] = C("Panel"), ["surface-2"] = C("Raised"), ["navy"] = C("Raised"), ["line"] = C("Line"), ["ink"] = C("Fg"), ["muted"] = C("Muted"),
                    ["accent"] = C("AccentDark"), ["on-accent"] = "#FFFFFF", ["accent-dark"] = C("Accent"), ["danger"] = C("Danger"), ["code"] = Theme.Current.Dark ? C("Bg") : "#1E1E1E", ["code-ink"] = "#D4D4D4", ["shadow"] = "none"
                }
            };
        }

        private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            var m = e.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(m)) return;
            var body = m.Substring(1);
            try
            {
                switch (m[0])
                {
                    case 'r': _ready = true; if (_waiting is { } w) { _waiting = null; Post(w); } break;
                    case 's': int n = body.IndexOf('\n'); _store.Put(body.Substring(0, n), body.Substring(n + 1)); break;
                    case 'd': _store.Delete(body); break;
                    case 'c': try { Clipboard.SetDataObject(body, true); } catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ } break;
                    case 'p': Dispatcher.BeginInvoke(new Action(() => Pick(body))); break;
                }
            }
            catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { Dispatcher.BeginInvoke(new Action(() => Ui.Error(Tr("Plan kaydedilemedi: ") + x.Message))); }
        }

        private void Post(Message m) { if (_ready && !_disposed) _web.CoreWebView2.PostWebMessageAsJson(Json(m)); else _waiting = m; }

        /// <summary>Shows a module of the page with these configurations.</summary>
        public void Open(string module, List<PlanConfig> configs) => Post(new Message { type = "load", module = module, configs = configs });

        private async void Pick(string card)
        {
            var store = new ConfigStore(App.Vault, App.ConfigDir);
            var rows = ConfigJob.Rows(await Task.Run(store.List), _ => true).Where(r => r.Versions.Count > 0).ToList();
            if (_disposed) return;
            if (rows.Count == 0) { Ui.Info(Tr("Henüz yapılandırma yedeği yok. Araçlar > Yapılandırma yedeği ile alabilirsiniz.")); return; }
            var d = new BackupPicker(rows) { Owner = Window.GetWindow(this) };
            if (d.ShowDialog() != true) return;
            var (configs, problems) = await Read(new List<ConfigTab.Row> { d.Result! });
            if (problems.Length > 0) Ui.Info(problems);
            if (configs.Count > 0) Post(new Message { type = "load", card = card, configs = configs });
        }

        /// <summary>Newest stored version of each device, and what could not be used.</summary>
        public static async Task<(List<PlanConfig>, string)> Read(List<ConfigTab.Row> rows)
        {
            var store = new ConfigStore(App.Vault, App.ConfigDir); var configs = new List<PlanConfig>(); var problems = new List<string>();
            foreach (var r in rows)
            {
                if (configs.Count == MaxDevices) { problems.Add(TrF($"Tek seferde en çok {MaxDevices} cihaz açılır; ilk {MaxDevices} cihaz alındı.")); break; }
                if (r.Versions.Count == 0) { problems.Add($"{r.Name}: {Tr("yedeği yok")}"); continue; }
                try
                {
                    var v = r.Versions[0]; var text = await Task.Run(() => store.Read(v));
                    if (!Supported(r.Session.Device, text)) { problems.Add($"{r.Name}: {Tr("bu üretici desteklenmiyor (yalnızca Cisco, Aruba CX ve Huawei VRP)")}"); continue; }
                    if (IsNxos(text)) problems.Add($"{r.Name}: {Tr("NX-OS: kurallar IOS-XE içindir, sonucu doğrulayın")}");
                    configs.Add(new PlanConfig { name = $"{r.Name} · {Tr("yedek")} {v.Started:dd.MM.yyyy HH:mm}", text = text });
                }
                catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { problems.Add($"{r.Name}: {e.Message}"); }
            }
            return (configs, string.Join("\n", problems));
        }

        /// <summary>The page would take any other text for the nearest of its three vendors and invent findings.</summary>
        public static bool Supported(string device, string text) => device switch
        {
            "cisco" or "huawei" or Connections.DeviceProfile.Custom or "" => true,
            "aruba" => !Regex.IsMatch(text, @"^\s*;.*(Configuration Editor|Ver #)", RegexOptions.Multiline), // ArubaOS-Switch
            _ => false
        };

        public static bool IsNxos(string text) => Regex.IsMatch(text, @"^(feature (nxapi|vpc|lacp|interface-vlan)|vdc \S+ id|boot nxos)\b", RegexOptions.Multiline);

        public override string? CloseWarning => null;
        public override void Activated() { if (_ready) _web.Focus(); }
        public override void ThemeChanged() { base.ThemeChanged(); if (_ready && !_disposed) Post(new Message { type = "theme", theme = Colors() }); }
        public override void Dispose() { _disposed = true; _web.Dispose(); }
    }

    /// <summary>Chooses one device that has a stored configuration.</summary>
    public sealed class BackupPicker : BrandWindow
    {
        private readonly ListView _list = new() { SelectionMode = SelectionMode.Single };
        public ConfigTab.Row? Result { get; private set; }

        public BackupPicker(List<ConfigTab.Row> rows)
        {
            Title = Tr("Yedekten seç"); Width = 620; Height = 460; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
            var filter = new TextBox { Tag = Tr("Ad, adres, klasör ya da etikete göre ara…"), Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetName(filter, Tr("Cihaz ara")); AutomationProperties.SetName(_list, Tr("Cihazlar"));
            var view = new GridView();
            foreach (var (h, p, w) in new[] { (Tr("Ad"), "Name", 170.0), (Tr("Adres"), "Address", 140.0), (Tr("Klasör"), "Folder", 140.0), (Tr("Son değişiklik"), "Last", 120.0) })
                view.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = new Binding(p) { Mode = BindingMode.OneWay } });
            _list.View = view;
            void Show()
            {
                var q = filter.Text.Trim();
                _list.ItemsSource = rows.Where(r => q.Length == 0 || $"{r.Name} {r.Address} {r.Folder} {r.Session.Tags}".IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                _list.SelectedIndex = 0;
            }
            void Take() { if (_list.SelectedItem is ConfigTab.Row r) { Result = r; DialogResult = true; } }
            filter.TextChanged += (_, _) => Show();
            _list.MouseDoubleClick += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is ConfigTab.Row) Take(); };
            var ok = new Button { Content = Tr("Kullan"), IsDefault = true, MinWidth = 90, Style = (Style)FindResource("Primary") }; ok.Click += (_, _) => Take();
            var cancel = new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            var root = new DockPanel { Margin = new Thickness(14) }; DockPanel.SetDock(filter, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(filter); root.Children.Add(buttons); root.Children.Add(_list); Content = root;
            Loaded += (_, _) => { Show(); filter.Focus(); };
        }
    }
}
