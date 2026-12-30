using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace NetcubeTerm.Views
{
    public static class AboutWindow
    {
        public static void Open()
        {
            var w = new BrandWindow { Title = Tr("Kısayollar ve hakkında"), Width = 520, SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var p = new StackPanel { Margin = new Thickness(20) };
            p.Children.Add(new TextBlock { Text = $"{Brand.Name} {Brand.Version}", FontSize = 18, FontWeight = FontWeights.SemiBold });
            p.Children.Add(new TextBlock { Text = Tr("© 2026 NetCube · MIT lisansı · açık kaynak"), Margin = new Thickness(0, 4, 0, 16) }.Paint(TextBlock.ForegroundProperty, "Muted"));
            foreach (var (what, key) in new[]
            {
                (Tr("Kopyala / yapıştır"), Tr("Fareyle seç / sağ tuş")), (Tr("Terminalde ara"), "Ctrl+Shift+F"), (Tr("Terminal metnini kaydet"), "Ctrl+Shift+S"), (Tr("İlk dokuz komutu gönder"), "Ctrl+Shift+1…9"),
                (Tr("Yazı boyutu"), Tr("Ctrl + fare tekerleği")), (Tr("Break sinyali (seri, Telnet)"), "Ctrl+Shift+B"), (Tr("Şimdi kilitle"), "Ctrl+Shift+L"), (Tr("Yeni oturum"), "Ctrl+N"), (Tr("Sekme değiştir / kapat"), "Ctrl+Tab / Ctrl+F4"), (Tr("RDP tam ekrandan çık"), "Ctrl+Alt+Break")
            })
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
                var k = new TextBlock { Text = key }.Paint(TextBlock.ForegroundProperty, "Muted"); DockPanel.SetDock(k, Dock.Right); row.Children.Add(k); row.Children.Add(new TextBlock { Text = what }); p.Children.Add(row);
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var web = new Button { Content = Tr("GitHub sayfası") }; web.Click += (_, _) => Process.Start(new ProcessStartInfo("https://github.com/eesen77/netcube-terminal") { UseShellExecute = true });
            buttons.Children.Add(web); buttons.Children.Add(new Button { Content = Tr("Kapat"), IsCancel = true, IsDefault = true, MinWidth = 86, Margin = new Thickness(8, 0, 0, 0) }); p.Children.Add(buttons);
            w.Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; w.ShowDialog();
        }
    }
}
