using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using NetcubeTerm.Core;

namespace NetcubeTerm.Views
{
    /// <summary>User flows behind the "Yedekle / içe aktar" menu.</summary>
    public static class BackupActions
    {
        private static async Task<T?> Busy<T>(Func<T> work) where T : class
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try { return await Task.Run(work); }
            finally { Mouse.OverrideCursor = null; }
        }

        public static async Task CreateBackup()
        {
            var extra = new[] { App.LogDir, App.ConfigDir, App.PlanDir }.Where(Directory.Exists).SelectMany(x => new DirectoryInfo(x).GetFiles("*.nclog")).ToList();
            bool hasLogs = extra.Count > 0;
            int what = !hasLogs ? 0 : Ui.Choose(Tr("Yedek al"), TrF($"Terminal kayıtları, cihaz yapılandırmaları ve değişiklik planları da yedeğe eklensin mi? ({LogInfo.FormatSize(extra.Sum(f => f.Length))})"), Tr("Yalnızca oturumlar"), Tr("Oturumlar ve kayıtlar"));
            if (what < 0) return;
            var d = new Microsoft.Win32.SaveFileDialog { Title = Tr("Yedeği kaydet"), Filter = Tr("NetcubeTerm yedeği|*") + Backup.Extension, FileName = $"NetcubeTerm-{DateTime.Now:yyyyMMdd-HHmm}{Backup.Extension}" };
            if (d.ShowDialog() != true || !App.SaveVault()) return;
            try
            {
                await Busy(() => { Backup.Create(App.VaultPath, what == 1 ? App.LogDir : null, d.FileName, what == 1 ? App.ConfigDir : null, what == 1 ? App.PlanDir : null); return ""; });
                Ui.Info(TrF($"Yedek alındı ({LogInfo.FormatSize(new FileInfo(d.FileName).Length)}).\n\nYedek şifrelidir ve bugünkü ana parolanızla açılır. Ana parolayı sonradan değiştirirseniz bu yedek eski parolayla açılmaya devam eder."));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(Tr("Yedek alınamadı: ") + e.Message); }
        }

        /// <summary>Returns true when sessions changed.</summary>
        public static async Task<bool> Restore()
        {
            var auto = App.BackupDir;
            var d = new Microsoft.Win32.OpenFileDialog { Title = Tr("Yedek dosyasını seçin"), Filter = TrF($"NetcubeTerm yedeği|*{Backup.Extension};*.ncv|Tüm dosyalar|*.*") };
            if (Directory.Exists(auto)) d.CustomPlaces.Add(new Microsoft.Win32.FileDialogCustomPlace(auto));
            if (d.ShowDialog() != true) return false;
            var file = d.FileName;
            Vault? old = null;
            while (old == null)
            {
                if (Ui.Prompt(Tr("Yedekten dön"), Tr("Yedeğin alındığı günkü ana parola:"), secret: true) is not { } pw) return false;
                try { old = await Busy(() => Backup.Open(file, pw)); }
                catch (WrongPasswordException) { Ui.Error(Tr("Parola bu yedeğe ait değil.")); }
                catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { Ui.Error(Tr("Yedek açılamadı: ") + e.Message); return false; }
            }
            var data = App.Vault.Data;
            int mode = Ui.Choose(Tr("Yedekten dön"), TrF($"Yedekte {Count(old.Data.Root)} oturum var, şu an {Count(data.Root)} oturumunuz var.\n\n") +
                Tr("Ayrı klasöre ekle: mevcut oturumlar durur, yedektekiler yeni bir klasöre gelir.\nYerine koy: mevcut oturumların yerini yedektekiler alır. Öncesinde bugünkü durumun yedeği alınır. Ana parolanız değişmez."),
                Tr("Ayrı klasöre ekle"), Tr("Yerine koy"));
            if (mode < 0) return false;
            try
            {
                if (mode == 1)
                {
                    if (!App.SaveVault()) return false;
                    Directory.CreateDirectory(auto);
                    Backup.Create(App.VaultPath, null, Path.Combine(auto, $"geri-donus-oncesi-{DateTime.Now:yyyyMMdd-HHmmss}{Backup.Extension}"));
                    data.Root = old.Data.Root; data.KnownHosts = old.Data.KnownHosts;
                    data.ServerRoot = old.Data.ServerRoot; data.FtpUser = old.Data.FtpUser; data.FtpPassword = old.Data.FtpPassword;
                    data.Snippets = old.Data.Snippets;
                }
                else
                {
                    var copy = old.Data.Root.DeepClone(); copy.Name = UniqueName(TrF($"Yedek {File.GetLastWriteTime(file):dd.MM.yyyy}"));
                    data.Root.Folders.Add(copy); CommandPacks.Merge(old.Data.Snippets, data.Snippets);
                    foreach (var k in old.Data.KnownHosts) if (!data.KnownHosts.ContainsKey(k.Key)) data.KnownHosts[k.Key] = k.Value;
                }
                if (!App.SaveVault()) return true;
                var logs = await Busy(() => (Backup.RestoreLogs(file, old, App.Vault, App.LogDir) + Backup.RestoreLogs(file, old, App.Vault, App.ConfigDir, "configs") + Backup.RestoreLogs(file, old, App.Vault, App.PlanDir, "plans")).ToString());
                Ui.Info(TrF($"{Count(old.Data.Root)} oturum geri yüklendi.") + (logs == "0" ? "" : TrF($"\n{logs} kayıt dosyası eklendi.")));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { Ui.Error(Tr("Geri yükleme tamamlanamadı: ") + e.Message); }
            return true;
        }

        public static async Task<Folder?> Import(bool moba)
        {
            var name = moba ? "MobaXterm" : "mRemoteNG";
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dir = Path.Combine(appData, name);
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = name + Tr(" dosyasını seçin"), InitialDirectory = Directory.Exists(dir) ? dir : "",
                Filter = (moba ? Tr("MobaXterm oturumları|*.mxtsessions;MobaXterm*.ini;*.mobaconf") : Tr("mRemoteNG bağlantıları|*.xml;*.backup")) + Tr("|Tüm dosyalar|*.*")
            };
            if (d.ShowDialog() != true) return null;
            ImportResult? r = null; var password = MRemoteImporter.DefaultPassword;
            try
            {
                if (new FileInfo(d.FileName).Length > 100 * 1024 * 1024) throw new InvalidDataException(Tr("Dosya çok büyük."));
                var bytes = File.ReadAllBytes(d.FileName);
                while (r == null)
                    try { r = await Busy(() => moba ? MobaXtermImporter.Parse(bytes) : MRemoteImporter.Parse(bytes, password)); }
                    catch (WrongPasswordException)
                    {
                        if (password != MRemoteImporter.DefaultPassword) Ui.Error(Tr("Parola yanlış."));
                        if (Ui.Prompt(Tr("mRemoteNG'den içe aktar"), Tr("Bu dosya parolayla korunuyor. mRemoteNG parolası:"), secret: true) is not { Length: > 0 } pw) return null;
                        password = pw;
                    }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is System.Xml.XmlException) { Ui.Error(Tr("İçe aktarılamadı: ") + e.Message); return null; }

            var text = TrF($"{r.Imported} oturum bulundu.");
            if (r.Skipped.Count > 0) text += TrF($"\n\n{r.Skipped.Count} oturum desteklenmediği için alınmayacak:\n") + string.Join("\n", r.Skipped.Take(12)) + (r.Skipped.Count > 12 ? "\n…" : "");
            foreach (var n in r.Notes) text += "\n\n" + n;
            if (r.Imported == 0) { Ui.Error(text); return null; }
            r.Root.Name = UniqueName(name);
            if (!Ui.Confirm(text + TrF($"\n\n\"{r.Root.Name}\" klasörüne eklensin mi?"))) return null;
            App.Vault.Data.Root.Folders.Add(r.Root);
            return r.Root;
        }

        private static int Count(Folder f) => f.Sessions.Count + f.Folders.Sum(Count);

        private static string UniqueName(string name)
        {
            var taken = new HashSet<string>(App.Vault.Data.Root.Folders.Select(f => f.Name));
            var result = name;
            for (int i = 2; taken.Contains(result); i++) result = $"{name} ({i})";
            return result;
        }
    }
}
