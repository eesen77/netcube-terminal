using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Search;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using Renci.SshNet;
using Renci.SshNet.Common;
using Session = NetcubeTerm.Core.Session;

namespace NetcubeTerm.Views
{
    /// <summary>An SFTP connection shared by a file tab and its editors; closes with the last of them. UI thread only.</summary>
    public sealed class SftpLink
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly Login _login = new();
        private readonly Route _route = new();
        private SftpClient? _client;
        private int _users = 1;

        public Session Session { get; }
        public SftpLink(Session s) => Session = s;
        public bool IsConnected => _client?.IsConnected == true;
        public void Release() { if (--_users > 0) return; _route.Dispose(); var c = _client; _client = null; if (c != null) Task.Run(() => c.Dispose()); }

        /// <summary>Returns a connected client, connecting (again) when needed.</summary>
        public async Task<SftpClient> GetAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (IsConnected) return _client!;
                _client?.Dispose(); _client = null;
                var c = await _route.ConnectAsync(Session, _login, i => new SftpClient(i));
                if (_users <= 0) { c.Dispose(); throw new OperationCanceledException(Tr("Sekme kapatıldı.")); }
                return _client = c;
            }
            finally { _gate.Release(); }
        }
    }

    /// <summary>Text editor for files on this computer. Keeps their encoding and line endings, and can type its text into open terminals.</summary>
    public sealed class EditorTab : TabView
    {
        private const int MaxSize = 20 * 1024 * 1024;
        private static string Filter => Tr("Metin ve yapılandırma|*.txt;*.cfg;*.conf;*.log;*.ini;*.json;*.xml;*.yml;*.yaml;*.sh;*.ps1;*.md;*.csv|Tüm dosyalar|*.*");
        private readonly Func<IEnumerable<TerminalTab>> _terminals;
        private string? _path;
        private CancellationTokenSource? _sending;
        private readonly TextEditor _edit = new() { ShowLineNumbers = true, Padding = new Thickness(6, 4, 0, 0) };
        private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        private readonly Button _send = new() { Content = Tr("Terminale gönder"), ToolTip = Tr("Seçili metni, seçim yoksa tüm dosyayı satır satır gönderir") };
        private readonly Button _syntaxButton = new(), _encodingButton = new(), _eolButton = new(), _viewButton = new() { Content = Tr("Görünüm") };
        private readonly WrapPanel _replace = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 8, 6) };
        private readonly TextBox _find = new() { Width = 150 }, _with = new() { Width = 150 };
        private readonly CheckBox _case = new() { Content = "Aa", ToolTip = Tr("Büyük/küçük harf ayrımı yap"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        private string? _syntax; // chosen by the user; null follows the file name
        private string? _eol = "\n"; // null keeps whatever the opened file has
        private Encoding _encoding = new UTF8Encoding(false);
        private DateTime _modified; private long _size;
        private bool _disposed;

        public EditorTab(Func<IEnumerable<TerminalTab>> terminals, Action newTab)
        {
            _terminals = terminals; Title = Tr("Adsız"); Glyph = "\uE70F"; AllowDrop = true;
            _edit.Paint(BackgroundProperty, "Bg").Paint(ForegroundProperty, "Fg").Paint(TextEditor.LineNumbersForegroundProperty, "Muted"); _edit.FontSize = App.Vault.Data.FontSize; SetFont();
            _edit.TextArea.SelectionBrush = new SolidColorBrush(Color.FromArgb(110, 90, 130, 170)); _edit.TextArea.SelectionForeground = null;
            _edit.Options.HighlightCurrentLine = true; _edit.Options.EnableHyperlinks = false; _edit.Options.EnableEmailHyperlinks = false;
            _edit.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.FromArgb(28, 128, 128, 128)); _edit.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
            Recolor(); Theme.Changed += Recolor;
            var search = SearchPanel.Install(_edit);
            Modified.AddValueChanged(_edit, OnModified);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save(false);
                else if (e.Key == Key.S && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Save(true);
                else if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.Control) ToggleReplace();
                else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) PickFile();
                else return;
                e.Handled = true;
            };
            PreviewDragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            PreviewDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f) { e.Handled = true; Open(f[0]); } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            void Tool(string glyph, string tip, Action act)
            {
                var b = new Button { Content = glyph, ToolTip = tip, Style = (Style)FindResource("IconButton"), Focusable = false };
                System.Windows.Automation.AutomationProperties.SetName(b, tip); b.Click += (_, _) => act(); buttons.Children.Add(b);
            }
            void Gap() { var line = new Border { Width = 1, Margin = new Thickness(5, 6, 5, 6) }; line.SetResourceReference(BackgroundProperty, "Line"); buttons.Children.Add(line); }
            Tool("\uE8A5", Tr("Yeni dosya"), () => newTab());
            Tool("\uE8E5", Tr("Aç (Ctrl+O)"), PickFile);
            Tool("\uE74E", Tr("Kaydet (Ctrl+S)"), () => Save(false));
            Tool("\uE792", Tr("Farklı kaydet (Ctrl+Shift+S)"), () => Save(true));
            Gap();
            Tool("\uE7A7", Tr("Geri al (Ctrl+Z)"), () => _edit.Undo());
            Tool("\uE7A6", Tr("Yinele (Ctrl+Y)"), () => _edit.Redo());
            Tool("\uE8C6", Tr("Kes (Ctrl+X)"), _edit.Cut);
            Tool("\uE8C8", Tr("Kopyala (Ctrl+C)"), _edit.Copy);
            Tool("\uE77F", Tr("Yapıştır (Ctrl+V)"), _edit.Paste);
            Gap();
            Tool("\uE721", Tr("Bul (Ctrl+F)"), () => { search.Open(); search.Reactivate(); });
            Tool("\uE8AB", Tr("Bul ve değiştir (Ctrl+H)"), ToggleReplace);
            Gap();
            _send.Click += (_, _) => SendClick(); _send.Margin = new Thickness(6, 0, 0, 0);
            var choices = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (b, name, act) in new (Button, string, Action)[] { (_syntaxButton, Tr("Söz dizimi"), SyntaxMenu), (_encodingButton, Tr("Kodlama"), EncodingMenu), (_eolButton, Tr("Satır sonu"), EolMenu), (_viewButton, Tr("Görünüm"), ViewMenu) })
            { b.ToolTip = name; b.Margin = new Thickness(6, 0, 0, 0); System.Windows.Automation.AutomationProperties.SetName(b, name); b.Click += (_, _) => act(); choices.Children.Add(b); }
            var bar = new WrapPanel { Margin = new Thickness(8, 6, 8, 6) }; // wraps in a split view
            bar.Children.Add(buttons); bar.Children.Add(_send); bar.Children.Add(choices);
            BuildReplace();
            _status.Margin = new Thickness(10, 4, 10, 5); _status.TextTrimming = TextTrimming.CharacterEllipsis;
            var root = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(_replace, Dock.Top); DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(bar); root.Children.Add(_replace); root.Children.Add(_status); root.Children.Add(_edit);
            Content = root;
            Status(Tr("Yeni dosya")); ShowChoices();
        }

        // The property itself: TextChanged can fire before the flag is updated.
        private static readonly System.ComponentModel.DependencyPropertyDescriptor Modified = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextEditor.IsModifiedProperty, typeof(TextEditor));
        private void OnModified(object? sender, EventArgs e) => PropertyChangedTitle();

        private string FileName => _path == null ? Tr("Adsız") : Path.GetFileName(_path);
        private void PropertyChangedTitle() => Title = FileName + (_edit.IsModified ? " •" : "");

        public override string? CloseWarning => _sending != null ? Tr("Metin hâlâ terminale gönderiliyor. Durdurulup kapatılsın mı?") : _edit.IsModified ? TrF($"\"{FileName}\" dosyasındaki değişiklikler kaydedilmedi. Yine de kapatılsın mı?") : null;

        private void Status(string text, bool error = false) { _status.Text = text; _status.ToolTip = text; _status.Paint(TextBlock.ForegroundProperty, error ? "Danger" : "Muted"); }

        private void PickFile()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = Filter };
            if (d.ShowDialog() == true) Open(d.FileName);
        }

        public void Open(string path)
        {
            if (_edit.IsModified && !Ui.Confirm(TrF($"\"{FileName}\" dosyasındaki değişiklikler kaydedilmedi. Yine de başka dosya açılsın mı?"), true)) return;
            try
            {
                var info = new FileInfo(path);
                if (info.Length > MaxSize) throw new InvalidDataException(Tr("Dosya düzenleyici için çok büyük (en fazla 20 MB)."));
                var text = Decode(File.ReadAllBytes(path), out var encoding);
                _encoding = encoding; _path = path; _eol = null; _syntax = null; _modified = info.LastWriteTimeUtc; _size = info.Length;
                _edit.Text = text; _edit.Document.UndoStack.ClearAll(); _edit.IsModified = false; _edit.ScrollToHome();
                PropertyChangedTitle(); Recolor(); ShowChoices();
                Status(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { Ui.Error(Tr("Dosya açılamadı: ") + e.Message); }
        }

        /// <summary>UTF-8 when valid, otherwise Latin-1, which maps every byte and so never damages the file.</summary>
        public static string Decode(byte[] b, out Encoding encoding)
        {
            if (b.Length >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF))
            { encoding = b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode; return encoding.GetString(b, 2, b.Length - 2); }
            if (b.Contains((byte)0)) throw new InvalidDataException(Tr("Bu bir metin dosyası değil."));
            bool bom = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
            encoding = new UTF8Encoding(bom, true);
            try { return encoding.GetString(b, bom ? 3 : 0, b.Length - (bom ? 3 : 0)); }
            catch (DecoderFallbackException) { encoding = Encoding.GetEncoding(28591, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); return encoding.GetString(b); }
        }

        private void Save(bool ask)
        {
            var path = _path;
            if (ask || path == null)
            {
                var d = new Microsoft.Win32.SaveFileDialog { Filter = Filter, FileName = _path == null ? "yeni.txt" : FileName, InitialDirectory = _path == null ? "" : Path.GetDirectoryName(_path) };
                if (d.ShowDialog() != true) return;
                path = d.FileName;
            }
            try
            {
                var text = _eol == null ? _edit.Text : WithEol(_edit.Text, _eol);
                byte[] body;
                try { body = _encoding.GetBytes(text); }
                catch (EncoderFallbackException)
                {
                    if (!Ui.Confirm(TrF($"Metin, dosyanın kodlamasında ({_encoding.WebName}) bulunmayan karakterler içeriyor. UTF-8 olarak kaydedilsin mi?"), true)) return;
                    _encoding = new UTF8Encoding(false); body = _encoding.GetBytes(text);
                }
                var info = new FileInfo(path!);
                if (path == _path && info.Exists && (info.LastWriteTimeUtc != _modified || info.Length != _size)
                    && !Ui.Confirm(Tr("Dosya, siz açtıktan sonra başka bir program tarafından değiştirilmiş. Üzerine yazılsın mı?"), true)) return;
                File.WriteAllBytes(path!, _encoding.GetPreamble().Concat(body).ToArray());
                info.Refresh(); _path = path; _modified = info.LastWriteTimeUtc; _size = info.Length;
                _edit.IsModified = false; PropertyChangedTitle(); Recolor(); ShowChoices();
                Status(TrF($"Kaydedildi {DateTime.Now:HH:mm:ss}  ·  {path}"));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(Tr("Kaydedilemedi: ") + e.Message); }
        }

        private void SendClick()
        {
            if (_sending != null) { _sending.Cancel(); return; }
            var text = _edit.SelectionLength > 0 ? _edit.SelectedText : _edit.Text;
            if (text.Trim().Length == 0) { Status(Tr("Gönderilecek metin yok."), true); return; }
            var open = _terminals().Where(t => t.State == TabState.Connected).ToList();
            if (open.Count == 0) { Ui.Info(Tr("Bağlı bir terminal yok. Önce cihaza bağlanın.")); return; }
            var menu = new ContextMenu { PlacementTarget = _send, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Item(string name, List<TerminalTab> to) { var m = new MenuItem { Header = name.Replace("_", "__") }; m.Click += (_, _) => _ = SendAsync(text, name, to); menu.Items.Add(m); }
            foreach (var t in open) Item(t.Title, new List<TerminalTab> { t });
            if (open.Count > 1) { menu.Items.Add(new Separator()); Item(TrF($"Bağlı {open.Count} terminalin hepsi"), open); }
            menu.IsOpen = true;
        }

        private async Task SendAsync(string text, string name, List<TerminalTab> to)
        {
            var lines = TerminalSender.Lines(text);
            if (!Ui.Confirm(TrF($"{(_edit.SelectionLength > 0 ? Tr("Seçili metin") : Tr("Dosyanın tamamı"))} ({lines.Count} satır) şuraya gönderilsin mi?\n\n{name}\n\nHer satır komut olarak çalıştırılır."), true)) return;
            if (_sending != null) return;
            using var stop = _sending = new CancellationTokenSource();
            _send.Content = Tr("Durdur");
            int sent = 0;
            try
            {
                if (await TerminalSender.SendAsync(lines, to, n => Status(TrF($"Gönderiliyor: {sent = n} / {lines.Count}")), stop.Token) < lines.Count)
                { Status(TrF($"Bağlantı koptu; {sent} / {lines.Count} satır gönderildi."), true); return; }
                Status(TrF($"{sent} satır gönderildi  ·  {name}"));
            }
            catch (OperationCanceledException) { if (!_disposed) Status(TrF($"Durduruldu; {sent} / {lines.Count} satır gönderildi."), true); }
            finally { _sending = null; _send.Content = Tr("Terminale gönder"); }
        }

        public static string WithEol(string text, string eol) => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", eol);

        private void ShowChoices()
        {
            _syntaxButton.Content = _syntax == null ? Tr("Otomatik") : _syntax.Length == 0 ? Tr("Düz metin") : _syntax;
            _encodingButton.Content = Encodings.FirstOrDefault(x => x.Make().Equals(_encoding) && x.Make().GetPreamble().Length == _encoding.GetPreamble().Length).Name
                ?? (_encoding is UTF8Encoding ? _encoding.GetPreamble().Length > 0 ? "UTF-8 BOM" : "UTF-8" : _encoding.WebName);
            var t = _edit.Text;
            _eolButton.Content = (_eol ?? (t.Contains("\r\n") ? "\r\n" : "\n")) == "\n" ? "Linux (LF)" : "Windows (CRLF)";
        }

        private static readonly (string Name, Func<Encoding> Make)[] Encodings =
        {
            ("UTF-8", () => new UTF8Encoding(false, true)), ("UTF-8 BOM", () => new UTF8Encoding(true, true)),
            (Tr("Türkçe (Windows-1254)"), () => Encoding.GetEncoding(1254, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)),
        };

        private static void Menu(Button at, IEnumerable<(string Name, bool On, Action Act)> items)
        {
            var menu = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var (name, on, act) in items) { var m = new MenuItem { Header = name, IsChecked = on }; m.Click += (_, _) => act(); menu.Items.Add(m); }
            menu.IsOpen = true;
        }

        private void SyntaxMenu()
        {
            (string, bool, Action) Item(string label, string? value) => (label, _syntax == value, () => { _syntax = value; Recolor(); ShowChoices(); });
            Menu(_syntaxButton, new[] { Item(Tr("Otomatik (dosya adına göre)"), null), Item(Tr("Düz metin"), ""), Item(Tr(ConfigSyntax), ConfigSyntax) }
                .Concat(HighlightingManager.Instance.HighlightingDefinitions.Select(d => d.Name).Where(n => n != ConfigSyntax).OrderBy(n => n).Select(n => Item(n, n))));
        }

        /// <summary>Applies to the next save; the text on screen stays as it is.</summary>
        private void EncodingMenu() => Menu(_encodingButton, Encodings.Select(x => (x.Name, (string)_encodingButton.Content == x.Name, (Action)(() => { _encoding = x.Make(); _edit.IsModified = true; ShowChoices(); }))));

        private void EolMenu() => Menu(_eolButton, new[] { ("Linux (LF)", "\n"), ("Windows (CRLF)", "\r\n") }.Select(x => (x.Item1, (string)_eolButton.Content == x.Item1, (Action)(() => { _eol = x.Item2; _edit.IsModified = true; ShowChoices(); }))));

        private void ViewMenu() => Menu(_viewButton, new (string, bool, Action)[]
        {
            (Tr("Satırları kaydır"), _edit.WordWrap, () => _edit.WordWrap = !_edit.WordWrap),
            (Tr("Boşluk ve sekmeleri göster"), _edit.Options.ShowTabs, () => _edit.Options.ShowTabs = _edit.Options.ShowSpaces = !_edit.Options.ShowTabs),
            (Tr("Satır numaraları"), _edit.ShowLineNumbers, () => _edit.ShowLineNumbers = !_edit.ShowLineNumbers),
        });

        // ---- Replace ----

        private void BuildReplace()
        {
            void Name(TextBox t, string n) { System.Windows.Automation.AutomationProperties.SetName(t, n); _replace.Children.Add(new TextBlock { Text = n, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); t.Margin = new Thickness(0, 0, 10, 0); _replace.Children.Add(t); }
            void Add(string text, Action act) { var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) }; b.Click += (_, _) => act(); _replace.Children.Add(b); }
            Name(_find, Tr("Aranan")); Name(_with, Tr("Yeni metin")); _replace.Children.Add(_case);
            Add(Tr("Sonrakini bul"), () => FindNext()); Add(Tr("Değiştir"), ReplaceOne); Add(Tr("Tümünü değiştir"), ReplaceAll);
            _replace.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.OriginalSource is TextBox) { e.Handled = true; FindNext(); } else if (e.Key == Key.Escape) { e.Handled = true; ToggleReplace(); } };
        }

        private void ToggleReplace()
        {
            bool show = _replace.Visibility != Visibility.Visible;
            _replace.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) { _edit.Focus(); return; }
            if (_edit.SelectionLength > 0 && !_edit.SelectedText.Contains("\n")) _find.Text = _edit.SelectedText;
            Dispatcher.BeginInvoke(new Action(() => { _find.Focus(); _find.SelectAll(); }));
        }

        private StringComparison Comparison => _case.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        private bool FindNext()
        {
            if (_find.Text.Length == 0) return false;
            var text = _edit.Text;
            int i = text.IndexOf(_find.Text, _edit.SelectionStart + _edit.SelectionLength, Comparison);
            if (i < 0) i = text.IndexOf(_find.Text, Comparison); // from the top again
            if (i < 0) { Status(Tr("Bulunamadı: ") + _find.Text, true); return false; }
            _edit.Select(i, _find.Text.Length); _edit.ScrollToLine(_edit.Document.GetLineByOffset(i).LineNumber);
            return true;
        }

        private void ReplaceOne()
        {
            if (_find.Text.Length > 0 && _edit.SelectedText.Equals(_find.Text, Comparison)) _edit.SelectedText = _with.Text;
            FindNext();
        }

        /// <summary>Start offsets of all matches, without overlaps.</summary>
        public static List<int> Matches(string text, string what, StringComparison how)
        {
            var found = new List<int>();
            if (what.Length > 0) for (int i = 0; (i = text.IndexOf(what, i, how)) >= 0; i += what.Length) found.Add(i);
            return found;
        }

        private void ReplaceAll()
        {
            var found = Matches(_edit.Text, _find.Text, Comparison);
            using (_edit.Document.RunUpdate()) // one undo step
                for (int i = found.Count - 1; i >= 0; i--) _edit.Document.Replace(found[i], _find.Text.Length, _with.Text);
            Status(TrF($"{found.Count} yer değiştirildi."));
        }

        private const string ConfigSyntax = "Yapılandırma";
        private void Recolor() => _edit.SyntaxHighlighting = _syntax == "" ? null : Highlighting(_syntax, FileName);

        private static IHighlightingDefinition Highlighting(string? syntax, string name)
        {
            var known = syntax == ConfigSyntax ? null : syntax != null ? HighlightingManager.Instance.GetDefinition(syntax) : HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(name));
            if (known == null)
            {
                using var r = XmlReader.Create(typeof(EditorTab).Assembly.GetManifestResourceStream("config.xshd")!);
                known = HighlightingLoader.Load(r, HighlightingManager.Instance);
            }
            // Keep every colour readable on the current background.
            foreach (var c in known.NamedHighlightingColors)
                if (!c.IsFrozen && c.Foreground?.GetColor(null) is { } f)
                {
                    double light = 0.3 * f.R + 0.59 * f.G + 0.11 * f.B;
                    if (Theme.Current.Dark && light < 130) f = Color.FromRgb((byte)(f.R / 2 + 127), (byte)(f.G / 2 + 127), (byte)(f.B / 2 + 127));
                    else if (!Theme.Current.Dark && light > 125) f = Color.FromRgb((byte)(f.R * 0.55), (byte)(f.G * 0.55), (byte)(f.B * 0.55));
                    else continue;
                    c.Foreground = new SimpleHighlightingBrush(f);
                }
            return known;
        }

        public override void Activated() => _edit.Focus();
        public override void SetFontSize(int px) => _edit.FontSize = px;
        public override void SetFont() => _edit.FontFamily = new FontFamily(App.Vault.Data.FontFamily + ", Cascadia Mono, Consolas");
        public override void Dispose() { if (_disposed) return; _disposed = true; _sending?.Cancel(); Theme.Changed -= Recolor; Modified.RemoveValueChanged(_edit, OnModified); }
    }
}
