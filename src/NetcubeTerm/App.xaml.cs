using System;
using System.IO;
using System.Windows;
using NetcubeTerm.Core;
using NetcubeTerm.Views;

namespace NetcubeTerm
{
    public partial class App : Application
    {
        private FileStream? _instanceLock;

        /// <summary>The unlocked vault; set before the main window opens.</summary>
        public static Vault Vault { get; private set; } = null!;
        public static string DataDir { get; private set; } = "";
        public static string VaultPath => Path.Combine(DataDir, "vault.ncv");
        public static string BackupDir => Path.Combine(DataDir, "backups");
        public static string ConfigDir => Path.Combine(DataDir, "configs");
        public static string PlanDir => Path.Combine(DataDir, "plans");
        public static string PlainLogDir => Vault.Data.PlainLogDir.Length > 0 ? Vault.Data.PlainLogDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Brand.Name);
        public static string LogDir => Path.Combine(DataDir, "logs");

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (_, a) =>
            {
                a.Handled = true;
                MessageBox.Show(a.Exception.Message, Brand.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            };
            DataDir = FindDataDir(e.Args);
            Lang.Load(DataDir);
            Theme.Load();
            try
            {
                Directory.CreateDirectory(DataDir);
                // Two instances would overwrite each other's changes in the vault.
                _instanceLock = new FileStream(Path.Combine(DataDir, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException)
            {
                MessageBox.Show(TrF($"{Brand.Name} zaten çalışıyor."), Brand.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(); return;
            }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show(TrF($"Veri klasörüne yazılamıyor:\n{DataDir}"), Brand.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(); return;
            }

            var unlock = new UnlockWindow(VaultPath);
            if (unlock.ShowDialog() != true) { Shutdown(); return; }
            Vault = unlock.Vault!;
            AutomaticBackup(false);
            var main = new MainWindow();
            main.Closed += (_, _) => Shutdown();
            MainWindow = main;
            main.Show();
            LockScreen.Watch();
        }

        protected override void OnExit(ExitEventArgs e) { _instanceLock?.Dispose(); base.OnExit(e); }

        /// <summary>--data &lt;dir&gt;, else a "data" folder beside the exe (portable use), else %APPDATA%.</summary>
        private static string FindDataDir(string[] args)
        {
            int i = Array.IndexOf(args, "--data");
            if (i >= 0 && i + 1 < args.Length) return Path.GetFullPath(args[i + 1]);
            var portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            return Directory.Exists(portable) ? portable
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Brand.Folder);
        }

        /// <summary>Daily safety copy. Failure must not keep the user from working.</summary>
        public static void AutomaticBackup(bool afterPasswordChange)
        {
            try { Backup.Automatic(VaultPath, BackupDir, afterPasswordChange); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(Tr("Otomatik yedek alınamadı: ") + e.Message); }
        }

        /// <summary>Saves the vault, reporting failure instead of losing it silently.</summary>
        public static bool SaveVault()
        {
            try { Vault.Save(); return true; }
            catch (Exception e)
            {
                MessageBox.Show(Tr("Kasa kaydedilemedi: ") + e.Message, Brand.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }
    }

    /// <summary>Product identity; change it here (and in the csproj) to rebrand.</summary>
    public static class Brand
    {
        public const string Name = "Netcube Term";
        /// <summary>Folder name for data. Existing vaults live there, so it must not follow a rename.</summary>
        public const string Folder = "NetcubeTerm";
        public static string Version => typeof(Brand).Assembly.GetName().Version.ToString(3);
    }
}
