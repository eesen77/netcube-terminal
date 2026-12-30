using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>Types prepared text into terminals.</summary>
    public static class TerminalSender
    {
        /// <summary>Lines as a terminal expects them: Enter is CR.</summary>
        public static List<byte[]> Lines(string text, bool enter = true)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n').Split('\n');
            return lines.Select((l, i) => Encoding.UTF8.GetBytes(l + (enter || i < lines.Length - 1 ? "\r" : ""))).ToList();
        }

        /// <summary>Line by line with a pause: consoles of network devices drop input that arrives too fast. Returns how many lines went out; fewer than given when a connection was lost.</summary>
        public static async Task<int> SendAsync(List<byte[]> lines, List<TerminalTab> to, Action<int> sent, CancellationToken stop)
        {
            int baud = to.Where(t => t.Session!.Protocol == Protocol.Serial).Select(t => t.Session!.BaudRate).DefaultIfEmpty(0).Min();
            for (int i = 0; i < lines.Count; i++)
            {
                if (to.Any(t => t.State != TabState.Connected)) return i;
                foreach (var t in to) t.SendInput(lines[i]);
                sent(i + 1);
                if (i + 1 < lines.Count) await Task.Delay(50 + (baud > 0 ? lines[i].Length * 10000 / baud : 0), stop);
            }
            return lines.Count;
        }
    }

    /// <summary>Manages the saved commands.</summary>
    public sealed class SnippetsTab : TabView
    {
        private readonly ListBox _list = new() { Width = 250, Margin = new Thickness(0, 0, 14, 0) };
        private readonly TextBox _name = new() { Tag = Tr("Örnek: Çalışan yapılandırma") };
        private readonly TextBox _group = new() { Tag = Tr("İsteğe bağlı; menüde ayrı başlık olur"), Margin = new Thickness(0, 0, 0, 10) };
        private readonly TextBox _text = new() { AcceptsReturn = true, AcceptsTab = true, VerticalContentAlignment = VerticalAlignment.Top, FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly CheckBox _run = new() { Content = Tr("Sonunda Enter'a bas (komutu çalıştır)"), IsChecked = true, Margin = new Thickness(0, 10, 0, 10) };
        private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        private Snippet? _current;

        private static List<Snippet> All => App.Vault.Data.Snippets;

        public SnippetsTab(Action<Snippet> send, Snippet? start = null)
        {
            Title = Tr("Komutlar"); Glyph = "\uE943";
            _list.Paint(BackgroundProperty, "Panel").Paint(ForegroundProperty, "Fg").Paint(BorderBrushProperty, "Line");
            System.Windows.Automation.AutomationProperties.SetName(_name, Tr("Komut adı")); System.Windows.Automation.AutomationProperties.SetName(_text, Tr("Komut metni"));
            var buttons = new WrapPanel();
            void Add(string text, Action act, bool primary = false)
            { var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6) }; if (primary) b.Style = (Style)FindResource("Primary"); b.Click += (_, _) => act(); buttons.Children.Add(b); }
            Add(Tr("Kaydet"), () => Save(), true);
            Add(Tr("Terminale gönder"), () => { if (Save()) send(_current!); });
            Add(Tr("Yeni"), () => { _list.SelectedItem = null; Show(null); _name.Focus(); });
            Add(Tr("Yukarı"), () => Move(-1)); Add(Tr("Aşağı"), () => Move(1));
            Add(Tr("Sil"), Delete);
            Button packs = null!; Add(Tr("Hazır komutlar…"), () => Packs(packs)); packs = (Button)buttons.Children[buttons.Children.Count - 1];
            System.Windows.Automation.AutomationProperties.SetName(_group, Tr("Grup"));
            buttons.Children.Add(_status);
            var top = new StackPanel();
            top.Children.Add(new TextBlock { Text = Tr("Grup"), Margin = new Thickness(0, 0, 0, 5) }); top.Children.Add(_group);
            top.Children.Add(new TextBlock { Text = Tr("Ad"), Margin = new Thickness(0, 0, 0, 5) }); top.Children.Add(_name);
            top.Children.Add(new TextBlock { Text = Tr("Komut ya da satırlar"), Margin = new Thickness(0, 10, 0, 5) });
            var bottom = new StackPanel(); bottom.Children.Add(new TextBlock { Text = Tr("Gönderirken sorulacak yerleri süslü parantezle yazın: interface {port} ya da varsayılan değerle {vlan=10}"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }.Paint(TextBlock.ForegroundProperty, "Muted")); bottom.Children.Add(_run); bottom.Children.Add(buttons);
            var form = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            form.Children.Add(top); form.Children.Add(bottom); form.Children.Add(_text);
            var root = new DockPanel { Margin = new Thickness(14) }; DockPanel.SetDock(_list, Dock.Left);
            root.Children.Add(_list); root.Children.Add(form);
            Content = root;
            _list.SelectionChanged += (_, _) => { if (_list.SelectedItem is Snippet s && s != _current) Show(s); };
            Refresh(null);
            Show(start);
        }

        /// <summary>Puts unsaved text, such as a recorded macro, into the form.</summary>
        public void Show(Snippet? s)
        {
            _current = s != null && All.Contains(s) ? s : null;
            _name.Text = s?.Name ?? ""; _group.Text = s?.Group ?? ""; _text.Text = (s?.Text ?? "").Replace("\n", "\r\n"); _run.IsChecked = s?.Run ?? true;
            _status.Text = "";
        }

        private void Refresh(Snippet? select) { _list.ItemsSource = All.ToList(); _list.SelectedItem = select; }

        private bool Save()
        {
            var text = _text.Text.Replace("\r\n", "\n");
            if (text.Length == 0) { _status.Text = Tr("Komut boş olamaz."); return false; }
            var s = _current;
            if (s == null) All.Add(s = _current = new Snippet());
            s.Group = _group.Text.Trim(); s.Text = text; s.Run = _run.IsChecked == true;
            s.Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : text.TrimStart().Split('\n')[0];
            _name.Text = s.Name;
            bool ok = App.SaveVault();
            Refresh(s); if (ok) _status.Text = Tr("Kaydedildi");
            return ok;
        }

        private void Packs(Button at)
        {
            var menu = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            foreach (var p in CommandPacks.All)
            {
                var m = new MenuItem { Header = p.vendor };
                m.Click += (_, _) => { int n = CommandPacks.Add(p.vendor, All); if (n > 0) App.SaveVault(); Refresh(_current); _status.Text = n > 0 ? TrF($"{p.vendor}: {n} komut eklendi") : TrF($"{p.vendor} komutları zaten var"); };
                menu.Items.Add(m);
            }
            menu.IsOpen = true;
        }

        private void Move(int step)
        {
            if (_current == null) return;
            int i = All.IndexOf(_current), to = i + step;
            if (to < 0 || to >= All.Count) return;
            All.RemoveAt(i); All.Insert(to, _current);
            App.SaveVault(); Refresh(_current);
        }

        private void Delete()
        {
            if (_current == null || !Ui.Confirm(TrF($"\"{_current.Name}\" silinsin mi?"), true)) return;
            All.Remove(_current); App.SaveVault(); Refresh(null); Show(null);
        }

        public override void Dispose() { }
    }
}
