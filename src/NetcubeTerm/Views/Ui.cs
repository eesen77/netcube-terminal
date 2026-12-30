using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>Window with the brand icon, theme colours and a dark title bar.</summary>
    public class BrandWindow : Window
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public BrandWindow()
        {
            this.Paint(BackgroundProperty, "Panel").Paint(ForegroundProperty, "Fg");
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
            UseLayoutRounding = true;
            SourceInitialized += (_, _) => TitleBar();
            Theme.Changed += TitleBar;
            Closed += (_, _) => Theme.Changed -= TitleBar;
        }

        private void TitleBar() { int dark = Theme.Current.Dark ? 1 : 0; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4); }
    }

    public static class Ui
    {
        public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

        public static string Glyph(Protocol p) => p switch
        {
            Protocol.Sftp => "\uEC50", Protocol.Telnet => "\uE968", Protocol.Serial => "\uE88E", Protocol.Rdp => "\uE7F4", Protocol.Shell => "\uE756", Protocol.Browser => "\uE774", Protocol.Raw => "\uE8EE", Protocol.Vnc => "\uE8A7", Protocol.Scp => "\uE8DE", _ => "\uE8D7"
        };

        /// <summary>Colour that follows theme changes.</summary>
        public static T Paint<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
        { element.SetResourceReference(property, key); return element; }

        public static bool Confirm(string text, bool warning = false) => Box(text, MessageBoxButton.YesNo,
            warning ? MessageBoxImage.Warning : MessageBoxImage.Question, warning ? MessageBoxResult.No : MessageBoxResult.Yes) == MessageBoxResult.Yes;

        public static void Error(string text) => Box(text, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);

        public static void Info(string text) => Box(text, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);

        /// <summary>Offers named choices; returns the index, or -1 when cancelled.</summary>
        public static int Choose(string title, string text, params string[] choices)
        {
            var w = new BrandWindow { Title = title, SizeToContent = SizeToContent.Height, Width = 460, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            int result = -1;
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                var b = new Button { Content = choices[i], Margin = new Thickness(0, 0, 8, 0) };
                b.Click += (_, _) => { result = index; w.DialogResult = true; };
                buttons.Children.Add(b);
            }
            buttons.Children.Add(new Button { Content = Tr("Vazgeç"), IsCancel = true });
            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }); panel.Children.Add(buttons);
            w.Content = panel;
            w.ShowDialog();
            return result;
        }

        // Always owned by the main window, so it cannot end up hidden behind it.
        private static MessageBoxResult Box(string text, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult preset) =>
            Application.Current.MainWindow is { IsLoaded: true } w ? MessageBox.Show(w, text, Brand.Name, buttons, image, preset) : MessageBox.Show(text, Brand.Name, buttons, image, preset);

        /// <summary>Asks for one line of text; null when cancelled.</summary>
        public static string? Prompt(string title, string label, string value = "", bool secret = false)
        {
            var w = new BrandWindow { Title = title, SizeToContent = SizeToContent.Height, Width = 400, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var text = new TextBox { Text = value }; var pass = new PasswordBox();
            Control input = secret ? pass : text;
            var ok = new Button { Content = Tr("Tamam"), IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), MinWidth = 86 };
            var cancel = new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 86, Margin = new Thickness(8, 0, 0, 0) };
            ok.Click += (_, _) => w.DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            panel.Children.Add(input); panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (_, _) => { input.Focus(); text.SelectAll(); };
            return w.ShowDialog() == true ? (secret ? pass.Password : text.Text) : null;
        }

        /// <summary>Asks whether to trust a host key and stores the answer. A changed key defaults to "No".</summary>
        public static bool TrustHostKey(Connections.HostKeyException e)
        {
            // Another tab may have asked the same question meanwhile.
            if (App.Vault.Data.KnownHosts.TryGetValue(e.HostId, out var now) && now == e.Fingerprint) return true;
            var details = TrF($"\n\nSunucu: {e.HostId}\nTür: {e.Algorithm}\nParmak izi: SHA256:{e.Fingerprint}\n\n");
            bool trust = e.Known == null
                ? Confirm(Tr("Bu sunucuya ilk kez bağlanılıyor.") + details + Tr("Anahtara güvenip kaydedilsin mi?"))
                : Confirm(Tr("DİKKAT: Sunucunun anahtarı DEĞİŞMİŞ!\nSunucu yeniden kurulmuş olabilir ya da biri bağlantıyı dinliyor olabilir.")
                    + details + TrF($"Eski parmak izi: SHA256:{e.Known}\n\nYeni anahtara yine de güvenilsin mi?"), true);
            if (!trust) return false;
            App.Vault.Data.KnownHosts[e.HostId] = e.Fingerprint;
            App.SaveVault();
            return true;
        }
    }
}
