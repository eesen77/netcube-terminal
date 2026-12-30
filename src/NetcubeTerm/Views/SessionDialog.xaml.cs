using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    public partial class SessionDialog : BrandWindow
    {
        private readonly bool _init;
        private Protocol _protocol;
        private string _key;
        private List<Tunnel> _tunnels;

        /// <summary>The edited copy; the original is not touched.</summary>
        public Session Result { get; }

        public SessionDialog(Session s, string title, Folder? folder = null)
        {
            InitializeComponent();
            MaxHeight = SystemParameters.WorkArea.Height; // the fields scroll on small screens
            Title = title; Owner = Application.Current.MainWindow;
            Result = s.Clone();
            // Only the port name goes into the box.
            TextSearch.SetTextPath(ComBox, "Tag");
            FillPorts();
            // Shows a cable plugged in while the dialog is open.
            ComBox.DropDownOpened += (_, _) => FillPorts();
            foreach (var b in new[] { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600 }) BaudBox.Items.Add(b.ToString());
            Fill(BitsBox, s.DataBits.ToString(), ("8", "8"), ("7", "7"), ("6", "6"), ("5", "5"));
            Fill(ParityBox, s.Parity, (Tr("Yok"), "None"), (Tr("Çift"), "Even"), (Tr("Tek"), "Odd"), ("Mark", "Mark"), ("Space", "Space"));
            Fill(StopBox, s.StopBits, ("1", "One"), ("1,5", "OnePointFive"), ("2", "Two"));
            Fill(FlowBox, s.FlowControl, (Tr("Yok"), "None"), (Tr("Yazılım (XON/XOFF)"), "XOnXOff"), (Tr("Donanım (RTS/CTS)"), "RequestToSend"));
            foreach (var c in new[] { "powershell.exe", "cmd.exe", "wsl.exe" }) CommandBox.Items.Add(c);
            foreach (var (p, text) in Kinds)
            {
                var tile = new StackPanel();
                tile.Children.Add(new TextBlock { Text = Ui.Glyph(p), FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) });
                tile.Children.Add(new TextBlock { Text = text, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
                var item = new ListBoxItem { Content = tile, Tag = p, IsSelected = p == s.Protocol };
                System.Windows.Automation.AutomationProperties.SetName(item, text);
                Kind.Items.Add(item);
            }
            CommandBox.Text = s.Command; UrlBox.Text = s.Protocol == Protocol.Browser ? s.Host : "";
            _protocol = s.Protocol; _key = s.PrivateKey;
            NameBox.Text = s.Name; HostBox.Text = s.Protocol == Protocol.Browser ? "" : s.Host; PortBox.Text = s.Port.ToString(); UserBox.Text = s.Username; PassBox.Password = s.Password;
            KeyPassBox.Password = s.KeyPassphrase; DomainBox.Text = s.Domain; ClipBox.IsChecked = s.RdpClipboard; DriveBox.IsChecked = s.RdpDrives;
            ComBox.Text = s.SerialPort; BaudBox.Text = s.BaudRate.ToString(); LogBox.IsChecked = s.LogEnabled; PlainBox.IsChecked = s.PlainLog; NotesBox.Text = s.Notes;
            EnableBox.Password = s.EnablePassword; AgentBox.IsChecked = s.UseAgent; ViewBox.IsChecked = s.ViewOnly; TagsBox.Text = s.Tags; _tunnels = s.Tunnels;
            // What the session gets from its folders when the fields stay empty.
            var data = App.Vault.Data; var empty = s.Clone(); empty.Username = empty.Password = empty.JumpId = ""; empty.Protocol = Protocol.Ssh;
            var given = VaultData.Resolve(empty, folder != null ? Path_(folder) : data.Root.PathTo(s.Id));
            if (given.Username.Length > 0) { UserBox.Tag = Tr("Klasörden: ") + given.Username; PassHint.Visibility = given.Password.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
            var none = (Tr("Yok (doğrudan bağlan)"), given.JumpId.Length > 0 || s.JumpId == Session.NoJump ? Session.NoJump : "");
            if (none.Item2.Length == 0) FolderDialog.FillJump(JumpBox, s.JumpId, s.Id, none);
            else FolderDialog.FillJump(JumpBox, s.JumpId, s.Id, (Tr("Klasörden: ") + (data.FindById(given.JumpId)?.DisplayName ?? Tr("Yok")), ""), none);
            ShowTunnels();
            _init = true;
            ShowKey(); Layout_();
            Loaded += (_, _) => NameBox.Focus();
        }

        private static List<Folder> Path_(Folder f) { var r = new List<Folder>(); for (Folder? x = f; x != null; x = App.Vault.Data.Root.ParentOf(x)) r.Add(x); return r; }

        private static readonly (Protocol, string)[] Kinds =
        {
            (Protocol.Ssh, "SSH"), (Protocol.Telnet, "Telnet"), (Protocol.Rdp, "RDP"), (Protocol.Vnc, "VNC"), (Protocol.Sftp, "SFTP"), (Protocol.Scp, "SCP"), (Protocol.Serial, Tr("Seri")), (Protocol.Raw, Tr("Ham TCP")), (Protocol.Shell, Tr("Kabuk")), (Protocol.Browser, Tr("Tarayıcı"))
        };

        private void FillPorts()
        {
            var text = ComBox.Text;
            var ports = SerialConnection.Ports(); var auto = SerialConnection.Candidates(ports);
            string found = auto.Count == 0 ? Tr("şu an takılı port yok") : auto.Count == 1 ? Tr("şu an ") + auto[0].port : TrF($"{auto.Count} port var, bağlanırken sorulur");
            ComBox.Items.Clear();
            ComBox.Items.Add(new ComboBoxItem { Content = $"{Tr(Session.AutoPort)}  ({found})", Tag = Session.AutoPort });
            foreach (var (port, device) in ports) ComBox.Items.Add(new ComboBoxItem { Content = device.Length > 0 ? $"{port}  –  {device}" : port, Tag = port });
            ComBox.Text = text;
        }

        private static void Fill(ComboBox box, string selected, params (string text, string value)[] items)
        {
            foreach (var (text, value) in items) box.Items.Add(new ComboBoxItem { Content = text, Tag = value, IsSelected = value == selected });
            if (box.SelectedIndex < 0) box.SelectedIndex = 0;
        }
        private static string Value(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem).Tag;

        private void KindChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_init) return;
            if (Kind.SelectedItem is not ListBoxItem { Tag: Protocol next }) return;
            // Follow the protocol's default port unless the user typed another one.
            if (PortBox.Text == Session.DefaultPort(_protocol).ToString() || PortBox.Text == "0") PortBox.Text = Session.DefaultPort(next).ToString();
            _protocol = next;
            Layout_();
        }

        private void Layout_()
        {
            static Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            bool ssh = _protocol == Protocol.Ssh || _protocol == Protocol.Sftp || _protocol == Protocol.Scp;
            bool net = ssh || _protocol == Protocol.Telnet || _protocol == Protocol.Rdp || _protocol == Protocol.Vnc || _protocol == Protocol.Raw;
            NetPanel.Visibility = V(net); JumpPanel.Visibility = V(net);
            ShellPanel.Visibility = V(_protocol == Protocol.Shell); UrlPanel.Visibility = V(_protocol == Protocol.Browser);
            AuthPanel.Visibility = V(ssh || _protocol == Protocol.Telnet || _protocol == Protocol.Rdp || _protocol == Protocol.Vnc); UserRow.Visibility = V(_protocol != Protocol.Vnc);
            TunnelPanel.Visibility = V(_protocol == Protocol.Ssh); ViewBox.Visibility = V(_protocol == Protocol.Vnc);
            EnableRow.Visibility = V(_protocol == Protocol.Ssh || _protocol == Protocol.Telnet);
            KeyPanel.Visibility = V(ssh);
            RdpPanel.Visibility = V(_protocol == Protocol.Rdp);
            SerialPanel.Visibility = V(_protocol == Protocol.Serial);
            PlainBox.Visibility = LogBox.Visibility = V(_protocol == Protocol.Ssh || _protocol == Protocol.Telnet || _protocol == Protocol.Serial || _protocol == Protocol.Shell || _protocol == Protocol.Raw);
        }

        private void ShowTunnels() { TunnelText.Text = _tunnels.Count == 0 ? Tr("Yok") : string.Join(",  ", _tunnels); TunnelText.ToolTip = string.Join("\n", _tunnels); }
        private void EditTunnels(object s, RoutedEventArgs e) { var d = new TunnelsDialog(this, _tunnels); if (d.ShowDialog() == true) { _tunnels = d.Result; ShowTunnels(); } }

        private void ShowKey() { KeyText.Text = _key.Length > 0 ? Tr("Kasada saklanıyor") : Tr("Yok"); KeyClear.Visibility = _key.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        private void ClearKey(object s, RoutedEventArgs e) { _key = ""; ShowKey(); }

        private void PickKey(object s, RoutedEventArgs e)
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
            var d = new Microsoft.Win32.OpenFileDialog { Title = Tr("Özel anahtar (OpenSSH, PEM ya da PPK)"), InitialDirectory = Directory.Exists(dir) ? dir : "" };
            if (d.ShowDialog(this) != true) return;
            var text = new FileInfo(d.FileName).Length < 64 * 1024 ? File.ReadAllText(d.FileName, Encoding.UTF8) : "";
            if (!text.Contains("PRIVATE KEY") && !text.StartsWith("PuTTY-User-Key-File", StringComparison.Ordinal))
            { Error.Text = Tr("Bu dosya bir özel anahtar değil (.pub dosyası seçilmiş olabilir)."); return; }
            Error.Text = ""; _key = text; ShowKey();
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            int port = 0, baud = 9600; var host = HostBox.Text.Trim();
            if (_protocol == Protocol.Serial)
            {
                if (ComBox.Text.Trim().Length == 0) { Error.Text = Tr("Seri portu seçin."); return; }
                if (!int.TryParse(BaudBox.Text, out baud) || baud < 50) { Error.Text = Tr("Hız geçersiz."); return; }
            }
            else if (_protocol == Protocol.Shell) { if (CommandBox.Text.Trim().Length == 0) { Error.Text = Tr("Çalıştırılacak komutu girin."); return; } }
            else if (_protocol == Protocol.Browser)
            {
                host = UrlBox.Text.Trim();
                if (!host.Contains("://")) host = "https://" + host;
                if (!Uri.TryCreate(host, UriKind.Absolute, out var u) || u.Scheme != "http" && u.Scheme != "https") { Error.Text = Tr("Web adresi geçersiz."); return; }
            }
            else
            {
                if (HostBox.Text.Trim().Length == 0) { Error.Text = Tr("Sunucu adresini girin."); return; }
                if (!int.TryParse(PortBox.Text, out port) || port < 1 || port > 65535) { Error.Text = Tr("Port 1 ile 65535 arasında olmalı."); return; }
            }
            var r = Result;
            r.Protocol = _protocol; r.Name = NameBox.Text.Trim(); r.Host = host; r.Command = CommandBox.Text.Trim(); r.Port = port; r.Username = UserBox.Text.Trim(); r.Password = PassBox.Password;
            r.PrivateKey = _key; r.KeyPassphrase = _key.Length > 0 ? KeyPassBox.Password : ""; r.Domain = DomainBox.Text.Trim();
            r.RdpClipboard = ClipBox.IsChecked == true; r.RdpDrives = DriveBox.IsChecked == true; r.SerialPort = ComBox.Text.Trim(); r.BaudRate = baud;
            r.DataBits = int.Parse(Value(BitsBox)); r.Parity = Value(ParityBox); r.StopBits = Value(StopBox); r.FlowControl = Value(FlowBox);
            r.LogEnabled = LogBox.IsChecked == true; r.PlainLog = PlainBox.IsChecked == true; r.Notes = NotesBox.Text;
            r.EnablePassword = EnableBox.Password; r.UseAgent = AgentBox.IsChecked == true; r.ViewOnly = ViewBox.IsChecked == true; r.Tags = TagsBox.Text.Trim(); r.Tunnels = _tunnels;
            r.JumpId = JumpPanel.Visibility == Visibility.Visible ? Value(JumpBox) : "";
            try { Route.Hops(r, App.Vault.Data); } catch (InvalidDataException x) { Error.Text = x.Message; return; }
            DialogResult = true;
        }
    }
}
