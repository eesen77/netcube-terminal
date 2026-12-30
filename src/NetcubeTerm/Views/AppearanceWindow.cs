using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetcubeTerm.Views
{
    /// <summary>Terminal, window, start and locking settings.</summary>
    public sealed class AppearanceWindow : BrandWindow
    {
        public AppearanceWindow(Action<int> previewOpacity)
        {
            var data = App.Vault.Data;
            Title = Tr("Ayarlar"); Owner = Application.Current.MainWindow; Width = 480; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var font = new ComboBox(); foreach (var f in Fonts()) font.Items.Add(f);
            if (!font.Items.Contains(data.FontFamily)) font.Items.Insert(0, data.FontFamily);
            font.SelectedItem = data.FontFamily;
            var size = new ComboBox(); foreach (var n in Enumerable.Range(8, 25)) size.Items.Add(n); size.SelectedItem = data.FontSize;
            var lines = new ComboBox(); foreach (var n in new[] { 1000, 5000, 20000, 50000, 100000, 200000 }) lines.Items.Add(new ComboBoxItem { Content = n.ToString("N0"), Tag = n, IsSelected = n == data.Scrollback });
            if (lines.SelectedIndex < 0) lines.SelectedIndex = 2;
            var opacity = new Slider { Minimum = 50, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true, Value = data.Opacity, VerticalAlignment = VerticalAlignment.Center };
            var percent = new TextBlock { Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            void ShowPercent() => percent.Text = Percent((int)opacity.Value);
            ShowPercent(); opacity.ValueChanged += (_, _) => { ShowPercent(); previewOpacity((int)opacity.Value); };
            var slider = new DockPanel(); DockPanel.SetDock(percent, Dock.Right); slider.Children.Add(percent); slider.Children.Add(opacity);
            var idle = new ComboBox(); foreach (var n in new[] { 0, 5, 10, 15, 30, 60 }) idle.Items.Add(new ComboBoxItem { Content = n == 0 ? Tr("Kapalı") : TrF($"{n} dakika boş kalınca"), Tag = n, IsSelected = n == data.LockMinutes });
            if (idle.SelectedIndex < 0) idle.SelectedIndex = 3;
            var withWindows = new CheckBox { Content = Tr("Windows kilitlenince de kilitle"), IsChecked = data.LockWithWindows, Margin = new Thickness(150, 0, 0, 12) };
            var tabs = new ComboBox(); foreach (var (text, n) in new[] { (Tr("Boş başla"), 0), (Tr("Son sekmeleri göster, bağlanma"), 1), (Tr("Son sekmeleri aç ve bağlan"), 2) }) tabs.Items.Add(new ComboBoxItem { Content = text, Tag = n, IsSelected = n == data.RestoreTabs });
            CheckBox Check(string text, bool on) => new() { Content = text, IsChecked = on, Margin = new Thickness(150, 0, 0, 12) };
            var reconnect = Check(Tr("Kopan bağlantıyı kendiliğinden yeniden kur"), data.AutoReconnect); var colours = Check(Tr("Çıktıda durumları ve adresleri renklendir"), data.Highlight);
            var stamps = Check(Tr("Günlük dosyasında her satıra saat ekle"), data.PlainLogStamps);
            var logDir = new TextBox { Text = data.PlainLogDir, Tag = App.PlainLogDir, ToolTip = Tr("Okunabilir günlük dosyalarının klasörü") };
            var pick = new Button { Content = Tr("Seç…"), Margin = new Thickness(8, 0, 0, 0) };
            pick.Click += (_, _) => { using var f = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = logDir.Text.Length > 0 ? logDir.Text : App.PlainLogDir }; if (f.ShowDialog() == System.Windows.Forms.DialogResult.OK) logDir.Text = f.SelectedPath; };
            var folder = new DockPanel(); DockPanel.SetDock(pick, Dock.Right); folder.Children.Add(pick); folder.Children.Add(logDir);
            var root = new StackPanel { Margin = new Thickness(18) };
            foreach (var (text, control) in new (string, FrameworkElement)[] { (Tr("Yazı tipi"), font), (Tr("Yazı boyutu"), size), (Tr("Geçmiş satır sayısı"), lines), (Tr("Pencere görünürlüğü"), slider), (Tr("Açılışta"), tabs), (Tr("Otomatik kilit"), idle), (Tr("Günlük klasörü"), folder) })
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                row.Children.Add(new Label { Content = text, Width = 150 }); row.Children.Add(control);
                System.Windows.Automation.AutomationProperties.SetName(control == slider ? opacity : control == folder ? logDir : control, text);
                root.Children.Add(row);
            }
            root.Children.Add(stamps); root.Children.Add(withWindows); root.Children.Add(reconnect); root.Children.Add(colours);
            var ok = new Button { Content = Tr("Kaydet"), IsDefault = true, MinWidth = 90, Style = (Style)Application.Current.FindResource("Primary") };
            ok.Click += (_, _) =>
            {
                var dir = logDir.Text.Trim(); if (dir.Length > 0 && !System.IO.Path.IsPathRooted(dir)) { Ui.Error(Tr("Günlük klasörü için tam yol girin.")); logDir.Focus(); return; }
                data.PlainLogDir = dir; data.PlainLogStamps = stamps.IsChecked == true;
                data.FontFamily = (string)font.SelectedItem; data.FontSize = (int)size.SelectedItem; data.Scrollback = (int)((ComboBoxItem)lines.SelectedItem).Tag; data.Opacity = (int)opacity.Value;
                data.LockMinutes = (int)((ComboBoxItem)idle.SelectedItem).Tag; data.LockWithWindows = withWindows.IsChecked == true;
                data.RestoreTabs = (int)((ComboBoxItem)tabs.SelectedItem).Tag; data.AutoReconnect = reconnect.IsChecked == true; data.Highlight = colours.IsChecked == true;
                DialogResult = true;
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) });
            root.Children.Add(buttons);
            Content = root;
        }

        /// <summary>Installed fonts whose letters all have the same width.</summary>
        public static List<string> Fonts()
        {
            var result = new List<string>();
            foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies)
                try
                {
                    if (!new Typeface(f, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var g)) continue;
                    double Width(char c) => g.CharacterToGlyphMap.TryGetValue(c, out var i) ? g.AdvanceWidths[i] : -1;
                    double w = Width('i');
                    if (w > 0 && w == Width('W') && w == Width('0') && w == Width('.'))
                        result.Add(f.FamilyNames.TryGetValue(System.Windows.Markup.XmlLanguage.GetLanguage("en-us"), out var name) ? name : f.Source);
                }
                catch (Exception e) when (e is System.IO.IOException || e is ArgumentException || e is NotSupportedException || e is UnauthorizedAccessException) { } // damaged font file
            return result.Distinct().OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}
