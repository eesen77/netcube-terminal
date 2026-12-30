using System;
using System.Windows;
using System.Windows.Controls;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>Credentials of one tab: asks for what is missing and stores the answer, if wanted, once the server accepted it.</summary>
    public sealed class Login
    {
        private Session? _current;
        private bool _save, _rejected;

        /// <summary>A login was stored as a new session.</summary>
        public static event Action<Session>? SessionAdded;

        /// <summary>Copy of the session with complete credentials; null when cancelled.</summary>
        public Session? Get(Session s)
        {
            if (_current != null) return _current;
            var c = s.Clone();
            // Another tab may have stored the login since this one was opened.
            if (App.Vault.Data.FindSaved(s) is { } saved && saved.Id == s.Id) { c.Username = saved.Username; c.Password = saved.Password; }
            c = App.Vault.Data.Resolve(c); // what the folder provides
            bool needPassword = c.PrivateKey.Length == 0 && (_rejected || c.Password.Length == 0 && !c.UseAgent);
            if ((c.Username.Length == 0 && c.Protocol != Protocol.Vnc || needPassword) && !Ask(c, needPassword)) return null;
            return _current = c;
        }

        /// <summary>The server refused the credentials: ask again next time, even when they are stored.</summary>
        public void Rejected() { _current = null; _save = false; _rejected = true; }

        /// <summary>Never got as far as checking the credentials; ask again only for what is not stored.</summary>
        public void Forget() { _current = null; _save = false; }

        public void Accepted()
        {
            _rejected = false;
            if (!_save || _current == null) return;
            _save = false;
            bool added = App.Vault.Data.StoreLogin(_current);
            App.SaveVault();
            if (added) SessionAdded?.Invoke(_current);
        }

        private bool Ask(Session c, bool needPassword)
        {
            var w = new BrandWindow { Title = c.DisplayName, SizeToContent = SizeToContent.Height, Width = 400, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var user = new TextBox { Text = c.Username }; var pass = new PasswordBox();
            System.Windows.Automation.AutomationProperties.SetName(user, Tr("Kullanıcı adı")); System.Windows.Automation.AutomationProperties.SetName(pass, Tr("Parola"));
            bool needUser = c.Protocol != Protocol.Vnc;
            bool known = App.Vault.Data.FindSaved(c) != null;
            var save = new CheckBox { Content = known ? Tr("Bu oturuma kaydet") : Tr("Oturumlara ekle ve kaydet"), IsChecked = App.Vault.Data.SaveLogins, Margin = new Thickness(0, 14, 0, 0),
                ToolTip = Tr("Sunucu kabul ederse ana parolanızla şifrelenip saklanır.") };
            var ok = new Button { Content = Tr("Bağlan"), IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), MinWidth = 86 };
            var cancel = new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 86, Margin = new Thickness(8, 0, 0, 0) };
            ok.Click += (_, _) => { if (needUser && user.Text.Trim().Length == 0) user.Focus(); else w.DialogResult = true; };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(18) };
            void Label(string t, double top) => panel.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 6) });
            if (needUser) { Label(_rejected ? TrF($"{c.Host} önceki girişi kabul etmedi. Kullanıcı adı:") : TrF($"{c.Host} için kullanıcı adı:"), 0); panel.Children.Add(user); }
            else Label(_rejected ? TrF($"{c.Host} parolayı kabul etmedi.") : c.Host, 0);
            if (needPassword) { Label(Tr("Parola:"), 12); panel.Children.Add(pass); }
            panel.Children.Add(save); panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (_, _) => { if (needPassword && (user.Text.Length > 0 || !needUser)) pass.Focus(); else user.Focus(); };
            if (w.ShowDialog() != true) return false;
            c.Username = user.Text.Trim();
            if (needPassword) c.Password = pass.Password;
            _save = save.IsChecked == true;
            if (App.Vault.Data.SaveLogins != _save) { App.Vault.Data.SaveLogins = _save; App.SaveVault(); }
            return true;
        }
    }
}
