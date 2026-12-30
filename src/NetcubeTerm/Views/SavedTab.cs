using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>A tab from the last run that has not been connected yet.</summary>
    public sealed class SavedTab : TabView
    {
        private readonly Button _connect = new() { Content = Tr("Bağlan"), IsDefault = false, MinWidth = 110 };
        /// <summary>How the session was open: "", "sftp" or "scp".</summary>
        public string Kind { get; }

        public SavedTab(Session s, string kind, Action<SavedTab> connect, Action connectAll)
        {
            Session = s; Kind = kind; Title = (kind.Length > 0 ? kind.ToUpperInvariant() + " · " : "") + s.DisplayName; Glyph = Ui.Glyph(kind == "sftp" ? Protocol.Sftp : kind == "scp" ? Protocol.Scp : s.Protocol);
            _connect.Style = (Style)FindResource("Primary"); _connect.Click += (_, _) => connect(this);
            var all = new Button { Content = Tr("Bekleyenlerin hepsine bağlan"), Margin = new Thickness(8, 0, 0, 0) }; all.Click += (_, _) => connectAll();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) }; buttons.Children.Add(_connect); buttons.Children.Add(all);
            var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            p.Children.Add(new TextBlock { Text = s.DisplayName, FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            p.Children.Add(new TextBlock { Text = Tr("Son çalışmadan kalan sekme; henüz bağlanmadı."), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }.Paint(TextBlock.ForegroundProperty, "Muted"));
            p.Children.Add(buttons); Content = p;
        }

        public override void Activated() => _connect.Focus();
        public override void Dispose() { }
    }

    /// <summary>Asks for the blanks of a saved command.</summary>
    public static class FieldPrompt
    {
        private static readonly Dictionary<string, string> Last = new();

        /// <summary>The text with every blank filled in; null when cancelled.</summary>
        public static string? Fill(Snippet s)
        {
            var fields = SnippetFields.Find(s.Text);
            if (fields.Count == 0) return s.Text;
            var w = new BrandWindow { Title = s.Name, SizeToContent = SizeToContent.Height, Width = 460, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                MaxHeight = SystemParameters.WorkArea.Height };
            var panel = new StackPanel { Margin = new Thickness(18) }; var inputs = new Dictionary<string, Control>();
            foreach (var (name, value) in fields)
            {
                Control c = SnippetFields.IsSecret(name) ? new PasswordBox { Password = value } : new TextBox { Text = Last.TryGetValue(name, out var l) ? l : value };
                AutomationProperties.SetName(c, name); inputs[name] = c;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 9) }; row.Children.Add(new Label { Content = name.Replace("_", "__"), Width = 130 }); row.Children.Add(c); panel.Children.Add(row);
            }
            string Value(string n) => inputs[n] is PasswordBox p ? p.Password : ((TextBox)inputs[n]).Text;
            var preview = new TextBlock { FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), TextWrapping = TextWrapping.Wrap }.Paint(TextBlock.ForegroundProperty, "Muted");
            void Show() => preview.Text = SnippetFields.Fill(s.Text, n => inputs[n] is PasswordBox p ? new string('•', p.Password.Length) : Value(n));
            foreach (var c in inputs.Values) { if (c is TextBox t) t.TextChanged += (_, _) => Show(); else ((PasswordBox)c).PasswordChanged += (_, _) => Show(); }
            Show(); panel.Children.Add(new ScrollViewer { Content = preview, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) });
            var ok = new Button { Content = Tr("Gönder"), IsDefault = true, MinWidth = 86, Style = (Style)Application.Current.FindResource("Primary") };
            ok.Click += (_, _) => { if (inputs.FirstOrDefault(i => Value(i.Key).Length == 0).Value is { } empty) empty.Focus(); else w.DialogResult = true; };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 86, Margin = new Thickness(8, 0, 0, 0) }); panel.Children.Add(buttons);
            w.Content = panel; w.Loaded += (_, _) => { var c = inputs.Values.First(); c.Focus(); (c as TextBox)?.SelectAll(); };
            if (w.ShowDialog() != true) return null;
            foreach (var i in inputs) if (i.Value is TextBox t) Last[i.Key] = t.Text;
            return SnippetFields.Fill(s.Text, Value);
        }
    }
}
