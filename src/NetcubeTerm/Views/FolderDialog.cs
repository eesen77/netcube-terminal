using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>Settings that the sessions of a folder use when their own are empty.</summary>
    public sealed class FolderDialog : BrandWindow
    {
        public FolderDialog(Folder f)
        {
            Title = Tr("Klasör ayarları"); Owner = Application.Current.MainWindow; Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var name = new TextBox { Text = f.Name }; var user = new TextBox { Text = f.Username }; var pass = new PasswordBox { Password = f.Password };
            var enable = new PasswordBox { Password = f.EnablePassword }; var domain = new TextBox { Text = f.Domain, Tag = Tr("İsteğe bağlı") }; var jump = new ComboBox();
            FillJump(jump, f.JumpId, "", (Tr("Belirtilmedi (üst klasöre bak)"), ""), (Tr("Yok (doğrudan bağlan)"), Session.NoJump));
            var root = new StackPanel { Margin = new Thickness(18) };
            void Row(string text, FrameworkElement control)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
                row.Children.Add(new Label { Content = text, Width = 140 }); row.Children.Add(control);
                AutomationProperties.SetName(control, text); root.Children.Add(row);
            }
            Row(Tr("Ad"), name);
            root.Children.Add(new TextBlock { Text = Tr("Aşağıdakileri bu klasördeki ve alt klasörlerdeki oturumlar, kendi alanları boşsa kullanır. En yakın klasör önceliklidir."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12) }.Paint(TextBlock.ForegroundProperty, "Muted"));
            Row(Tr("Kullanıcı adı"), user); Row(Tr("Parola"), pass); Row(Tr("Enable parolası"), enable); Row(Tr("Etki alanı (RDP)"), domain); Row(Tr("Atlama sunucusu"), jump);
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap }.Paint(TextBlock.ForegroundProperty, "Danger"); root.Children.Add(error);
            var ok = new Button { Content = Tr("Kaydet"), IsDefault = true, MinWidth = 90, Style = (Style)Application.Current.FindResource("Primary") };
            ok.Click += (_, _) =>
            {
                if (name.Text.Trim().Length == 0) { error.Text = Tr("Klasör adı boş olamaz."); return; }
                if (pass.Password.Length > 0 && user.Text.Trim().Length == 0) { error.Text = Tr("Parola için kullanıcı adı da girin."); return; }
                f.Name = name.Text.Trim(); f.Username = user.Text.Trim(); f.Password = pass.Password; f.EnablePassword = enable.Password; f.Domain = domain.Text.Trim(); f.JumpId = (string)((ComboBoxItem)jump.SelectedItem).Tag;
                DialogResult = true;
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(new Button { Content = Tr("Vazgeç"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) });
            root.Children.Add(buttons); Content = root;
            Loaded += (_, _) => name.Focus();
        }

        /// <summary>Fills a list with fixed entries and every SSH session except one.</summary>
        internal static void FillJump(ComboBox box, string selected, string except, params (string text, string id)[] fixedItems)
        {
            foreach (var (text, id) in fixedItems) box.Items.Add(new ComboBoxItem { Content = text, Tag = id });
            foreach (var j in App.Vault.Data.Root.All().Where(j => j.Protocol == Protocol.Ssh && j.Id != except).OrderBy(j => j.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                box.Items.Add(new ComboBoxItem { Content = j.Name.Length > 0 ? $"{j.Name}  ({j.Endpoint})" : j.Endpoint, Tag = j.Id });
            var items = box.Items.Cast<ComboBoxItem>();
            if (!items.Any(i => (string)i.Tag == selected)) box.Items.Add(new ComboBoxItem { Content = Tr("Silinmiş oturum"), Tag = selected });
            box.SelectedItem = items.First(i => (string)i.Tag == selected);
        }
    }
}
