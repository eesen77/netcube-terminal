using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NetcubeTerm.Views
{
    /// <summary>
    /// Hides every window until the master password is entered. Connections and transfers keep running, so the
    /// data stays in memory: this protects an unattended screen, not a computer someone else controls.
    /// </summary>
    public static class LockScreen
    {
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc e, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size; public uint Time; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput i);

        private static readonly List<IntPtr> Hidden = new();
        private static readonly uint Me = (uint)Process.GetCurrentProcess().Id;
        private static UnlockWindow? _window;

        public static bool Locked => _window != null;

        /// <summary>Starts watching for idle time and for Windows being locked.</summary>
        public static void Watch()
        {
            var ui = Application.Current.Dispatcher;
            var idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            idle.Tick += (_, _) => { int m = App.Vault.Data.LockMinutes; if (m > 0 && IdleTime() >= TimeSpan.FromMinutes(m)) Lock(); };
            idle.Start();
            SessionSwitchEventHandler onSwitch = (_, e) => { if (e.Reason == SessionSwitchReason.SessionLock) ui.BeginInvoke(new Action(() => { if (App.Vault.Data.LockWithWindows) Lock(); })); };
            SystemEvents.SessionSwitch += onSwitch;
            Application.Current.Exit += (_, _) => SystemEvents.SessionSwitch -= onSwitch; // static event
        }

        /// <summary>Time since the last key or mouse use anywhere in Windows.</summary>
        private static TimeSpan IdleTime()
        {
            var i = new LastInput { Size = 8 };
            return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.Time)) : TimeSpan.Zero;
        }

        public static void Lock()
        {
            if (_window != null) return;
            var w = _window = new UnlockWindow(App.Vault);
            w.Show();
            var own = new WindowInteropHelper(w).Handle;
            // Messages can still open windows while locked, so hiding goes on.
            void Hide() => EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out var pid);
                if (pid == Me && h != own && IsWindowVisible(h)) { ShowWindow(h, 0); if (!Hidden.Contains(h)) Hidden.Add(h); }
                return true;
            }, IntPtr.Zero);
            Hide();
            var again = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(200) };
            again.Tick += (_, _) => Hide(); again.Start();
            w.Closed += (_, _) =>
            {
                again.Stop(); _window = null;
                foreach (var h in Hidden)
                    // Menus and tooltips are not brought back.
                    if (IsWindow(h) && (HwndSource.FromHwnd(h) is not { } s || s.RootVisual is Window)) ShowWindow(h, 8);
                Hidden.Clear();
                Application.Current.MainWindow?.Activate();
            };
        }
    }
}
