using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    public sealed class LogsTab : TabView
    {
        private readonly ListView _list = new() { SelectionMode = SelectionMode.Extended };
        private readonly TextBox _filter = new() { Tag = Tr("Ada ya da adrese göre ara…"), Margin = new Thickness(0, 0, 8, 0) };
        private readonly Action<LogInfo> _open;
        private List<LogInfo> _all = new();

        public LogsTab(Action<LogInfo> open)
        {
            _open = open;
            Title = Tr("Oturum kayıtları"); Glyph = "\uE81C";
            var bar = new DockPanel { Margin = new Thickness(10) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (text, act) in new (string, Action)[] { (Tr("Aç"), OpenSelected), (Tr("Metin olarak dışa aktar"), Export), (Tr("Sil"), Delete), (Tr("Yenile"), Refresh) })
            {
                var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0) };
                b.Click += (_, _) => act();
                buttons.Children.Add(b);
            }
            DockPanel.SetDock(buttons, Dock.Right);
            bar.Children.Add(buttons); bar.Children.Add(_filter);
            _filter.TextChanged += (_, _) => ApplyFilter();
            var view = new GridView();
            foreach (var (h, p, w) in new[] { (Tr("Tarih"), "Started", 150.0), (Tr("Oturum"), "Name", 240.0), (Tr("Adres"), "Endpoint", 260.0), (Tr("Boyut"), "SizeText", 90.0) })
            {
                var binding = new Binding(p);
                if (p == "Started") binding.StringFormat = "dd.MM.yyyy HH:mm";
                view.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = binding });
            }
            _list.View = view;
            _list.MouseDoubleClick += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is LogInfo) OpenSelected(); };
            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar); root.Children.Add(_list);
            Content = root;
        }

        public override void Activated() => Refresh();

        private async void Refresh()
        {
            _all = await Task.Run(() => SessionLogReader.List(App.Vault, App.LogDir));
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var q = _filter.Text.Trim();
            _list.ItemsSource = _all.Where(l => q.Length == 0 || (l.Name + " " + l.Endpoint).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
        }

        private List<LogInfo> Selected() => _list.SelectedItems.Cast<LogInfo>().ToList();
        private void OpenSelected() { foreach (var l in Selected().Take(10)) _open(l); }

        private async void Export()
        {
            if (Selected() is not { Count: 1 } sel) { Ui.Error(Tr("Dışa aktarmak için tek bir kayıt seçin.")); return; }
            int stamps = Ui.Choose(Tr("Dışa aktar"), Tr("Her satırın başına tarih ve saat eklensin mi?"), Tr("Yalnızca metin"), Tr("Saat damgalı"));
            if (stamps < 0) return;
            var d = new Microsoft.Win32.SaveFileDialog { Filter = Tr("Metin dosyası|*.txt"), FileName = SftpTab.SafeName($"{sel[0].Name}-{sel[0].Started:yyyyMMdd-HHmm}.txt"), Title = Tr("Şifresiz metin olarak kaydet") };
            if (d.ShowDialog() != true) return;
            try
            {
                if (!await Task.Run(() =>
                {
                    if (SessionLogReader.ToText(App.Vault, sel[0].Path, stamps == 1) is not { } text) return false;
                    File.WriteAllText(d.FileName, text, new UTF8Encoding(true));
                    return true;
                })) Ui.Error(Tr("Bu kayıt eski bir sürümle alınmış, içinde saat bilgisi yok. Saatsiz olarak dışa aktarın."));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(e.Message); }
        }

        private void Delete()
        {
            var sel = Selected();
            if (sel.Count == 0 || !Ui.Confirm(TrF($"{sel.Count} kayıt kalıcı olarak silinsin mi?"), true)) return;
            foreach (var l in sel) try { File.Delete(l.Path); } catch (IOException) { Ui.Error(TrF($"\"{l.Name}\" silinemedi; oturum hâlâ açık olabilir.")); }
            Refresh();
        }

        public override void Dispose() { }
    }
}
