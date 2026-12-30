using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>Edits the port forwardings of an SSH session.</summary>
    public sealed class TunnelsDialog : BrandWindow
    {
        private sealed class Row { public ComboBox Kind = null!; public TextBox Listen = null!, Target = null!; public Panel View = null!; }
        private readonly List<Row> _rows = new();
        private readonly StackPanel _list = new();
        private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

        public List<Tunnel> Result { get; private set; } = new();

        public TunnelsDialog(Window owner, IEnumerable<Tunnel> tunnels)
        {
            Title = Tr("SSH tünelleri"); Owner = owner; Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _error.Paint(TextBlock.ForegroundProperty, "Danger");
            var help = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Text =
                Tr("Tüneller SSH oturumu bağlanınca açılır, kapanınca kapanır. Bu bilgisayardaki portlara yalnızca bu bilgisayardan ulaşılır.\n") +
                Tr("Yerel: buradaki port, sunucunun ulaşabildiği hedefe gider.  Uzak: sunucudaki port, buradan ulaşılan hedefe gider.  SOCKS: tarayıcı vekil sunucusu.") }.Paint(TextBlock.ForegroundProperty, "Muted");
            var add = new Button { Content = Tr("Tünel ekle"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            add.Click += (_, _) => Add(new Tunnel());
            var ok = new Button { Content = Tr("Tamam"), IsDefault = true, MinWidth = 90, Style = (Style)Application.Current.FindResource("Primary") };
            ok.Click += (_, _) => Save();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) });
            var root = new StackPanel { Margin = new Thickness(18) };
            foreach (var x in new UIElement[] { help, _list, add, _error, buttons }) root.Children.Add(x);
            Content = root;
            foreach (var t in tunnels) Add(t);
            if (_rows.Count == 0) Add(new Tunnel());
        }

        private void Add(Tunnel t)
        {
            var r = new Row
            {
                Kind = new ComboBox { Width = 95 }, View = new DockPanel { Margin = new Thickness(0, 0, 0, 7) },
                Listen = new TextBox { Width = 75, Margin = new Thickness(8, 0, 0, 0), Tag = "Port", MaxLength = 5, Text = t.Listen > 0 ? t.Listen.ToString() : "" },
                Target = new TextBox { Margin = new Thickness(8, 0, 0, 0), Tag = Tr("Hedef: 10.0.0.5:80"), Text = t.Host.Length > 0 ? $"{(t.Host.Contains(":") ? $"[{t.Host}]" : t.Host)}:{t.Port}" : "" }
            };
            foreach (var (text, kind) in new[] { (Tr("Yerel"), "L"), (Tr("Uzak"), "R"), ("SOCKS", "D") }) r.Kind.Items.Add(new ComboBoxItem { Content = text, Tag = kind, IsSelected = t.Kind == kind });
            r.Kind.SelectionChanged += (_, _) => r.Target.Visibility = Kind(r) == "D" ? Visibility.Hidden : Visibility.Visible;
            r.Target.Visibility = t.Kind == "D" ? Visibility.Hidden : Visibility.Visible;
            AutomationProperties.SetName(r.Kind, Tr("Tür")); AutomationProperties.SetName(r.Listen, Tr("Dinlenen port")); AutomationProperties.SetName(r.Target, Tr("Hedef"));
            var remove = new Button { Content = Tr("Sil"), Margin = new Thickness(8, 0, 0, 0) };
            remove.Click += (_, _) => { _rows.Remove(r); _list.Children.Remove(r.View); };
            DockPanel.SetDock(r.Kind, Dock.Left); DockPanel.SetDock(r.Listen, Dock.Left); DockPanel.SetDock(remove, Dock.Right);
            foreach (var x in new UIElement[] { r.Kind, r.Listen, remove, r.Target }) r.View.Children.Add(x);
            _rows.Add(r); _list.Children.Add(r.View);
        }

        private static string Kind(Row r) => (string)((ComboBoxItem)r.Kind.SelectedItem).Tag;

        /// <summary>Null when the text is not a valid tunnel.</summary>
        public static Tunnel? Parse(string kind, string listen, string target)
        {
            if (!int.TryParse(listen.Trim(), out var port) || port < 1 || port > 65535) return null;
            if (kind == "D") return new Tunnel { Kind = kind, Listen = port };
            // Reuses the address rules of the quick connect box; the port is required here.
            var t = target.Trim();
            if (t.Contains("@") || t.Contains("/") || QuickConnect.Parse("telnet://" + t) is not { } s || !t.EndsWith(":" + s.Port)) return null;
            return new Tunnel { Kind = kind, Listen = port, Host = s.Host, Port = s.Port };
        }

        private void Save()
        {
            var result = new List<Tunnel>();
            foreach (var r in _rows)
            {
                if (r.Listen.Text.Trim().Length == 0 && r.Target.Text.Trim().Length == 0) continue;
                if (Parse(Kind(r), r.Listen.Text, r.Target.Text) is not { } t) { _error.Text = Tr("Dinlenen port 1-65535 arasında, hedef \"adres:port\" biçiminde olmalı."); r.Listen.Focus(); return; }
                if (result.Any(x => x.Listen == t.Listen && (x.Kind == "R") == (t.Kind == "R"))) { _error.Text = TrF($"{t.Listen} portu iki kez kullanılmış."); return; }
                result.Add(t);
            }
            Result = result; DialogResult = true;
        }
    }
}
