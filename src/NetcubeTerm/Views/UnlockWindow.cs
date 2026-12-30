using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    public sealed class UnlockWindow : BrandWindow
    {
        public const int MinPassword = 8;
        private readonly string _path;
        private readonly bool _create;
        private readonly PasswordBox _pass = new(), _again = new();
        private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        private readonly Button _ok = new() { IsDefault = true, Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(14, 9, 14, 9) };

        public Vault? Vault { get; private set; }

        public UnlockWindow(string path)
        {
            _path = path; _create = !File.Exists(path);
            Title = Brand.Name; Width = 380; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var p = new StackPanel { Margin = new Thickness(30, 26, 30, 28) };
            p.Children.Add(new Image { Source = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico"), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).First(), Width = 56, Height = 56 });
            p.Children.Add(new TextBlock { Text = Brand.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 4) });
            p.Children.Add(new TextBlock
            {
                Text = _create ? Tr("Oturumlarınızı şifreleyecek ana parolayı belirleyin. Bu parola unutulursa kayıtlar kurtarılamaz.") : Tr("Kasayı açmak için ana parolanızı girin."),
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 18)
            }.Paint(TextBlock.ForegroundProperty, "Muted"));
            p.Children.Add(new Label { Content = Tr("Ana parola"), Margin = new Thickness(0, 0, 0, 5) });
            p.Children.Add(_pass);
            if (_create)
            {
                p.Children.Add(new Label { Content = Tr("Ana parola (tekrar)"), Margin = new Thickness(0, 10, 0, 5) });
                p.Children.Add(_again);
            }
            _error.Foreground = Ui.Brush("Danger"); _error.Visibility = Visibility.Collapsed;
            p.Children.Add(_error);
            _ok.Content = _create ? Tr("Kasayı oluştur") : Tr("Kilidi aç");
            _ok.Style = (Style)FindResource("Primary");
            _ok.Click += Submit;
            p.Children.Add(_ok);
            Content = p;
            Loaded += (_, _) => { Activate(); _pass.Focus(); };
        }

        public static string? Validate(string a, string b) =>
            a.Length < MinPassword ? TrF($"Ana parola en az {MinPassword} karakter olmalı.") : a != b ? Tr("Parolalar aynı değil.") : null;

        private async void Submit(object sender, RoutedEventArgs e)
        {
            var pw = _pass.Password;
            var problem = _create ? Validate(pw, _again.Password) : pw.Length == 0 ? Tr("Ana parolayı girin.") : null;
            if (problem != null) { ShowError(problem); return; }
            _ok.IsEnabled = _pass.IsEnabled = _again.IsEnabled = false;
            _error.Visibility = Visibility.Collapsed;
            try
            {
                Vault = await Task.Run(() => _create ? Vault.Create(_path, pw) : Vault.Open(_path, pw));
                DialogResult = true;
            }
            catch (Exception ex)
            {
                _ok.IsEnabled = _pass.IsEnabled = _again.IsEnabled = true;
                ShowError(ex.Message);
                _pass.SelectAll(); _pass.Focus();
            }
        }

        private void ShowError(string text) { _error.Text = text; _error.Visibility = Visibility.Visible; }
    }
}
