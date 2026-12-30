using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace NetcubeTerm.Connections
{
    /// <summary>Local shell on a Windows pseudo console (ConPTY, Windows 10 1809+).</summary>
    public sealed class ShellConnection : ITerminalConnection
    {
        private readonly string _command;
        private readonly object _lock = new();
        private IntPtr _pty;
        private FileStream? _in, _out;
        private volatile bool _disposed;

        public event Action<byte[]>? Data;
        public event Action<string>? Closed;
        public bool Lost => false;

        public ShellConnection(string command) => _command = command;

        public void Connect(int cols, int rows)
        {
            if (!CreatePipe(out var ptyIn, out var ourIn, IntPtr.Zero, 0) || !CreatePipe(out var ourOut, out var ptyOut, IntPtr.Zero, 0)) throw new Win32Exception();
            int hr = CreatePseudoConsole(Size(cols, rows), ptyIn, ptyOut, 0, out _pty);
            ptyIn.Dispose(); ptyOut.Dispose();
            _in = new FileStream(ourIn, FileAccess.Write, 1); _out = new FileStream(ourOut, FileAccess.Read, 1);
            Marshal.ThrowExceptionForHR(hr);

            IntPtr process;
            var listSize = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref listSize);
            var list = Marshal.AllocHGlobal(listSize);
            try
            {
                if (!InitializeProcThreadAttributeList(list, 1, 0, ref listSize)
                    || !UpdateProcThreadAttribute(list, 0, (IntPtr)0x20016 /* PSEUDOCONSOLE */, _pty, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();
                var si = new StartupInfoEx { AttributeList = list };
                si.Info.cb = Marshal.SizeOf<StartupInfoEx>();
                si.Info.dwFlags = 0x100; // USESTDHANDLES with none given: do not leak our own redirected handles
                if (!CreateProcess(null, new System.Text.StringBuilder(_command), IntPtr.Zero, IntPtr.Zero, false, 0x80000 /* EXTENDED_STARTUPINFO */,
                        IntPtr.Zero, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ref si, out var pi)) throw new Win32Exception();
                CloseHandle(pi.hThread);
                process = pi.hProcess;
                DeleteProcThreadAttributeList(list);
            }
            finally { Marshal.FreeHGlobal(list); }
            new Thread(ReadLoop) { IsBackground = true, Name = "shell-read" }.Start();
            new Thread(() => { WaitForSingleObject(process, -1); CloseHandle(process); ClosePty(); }) { IsBackground = true, Name = "shell-wait" }.Start();
        }

        private void ReadLoop()
        {
            var buf = new byte[32 * 1024];
            try
            {
                int n;
                while ((n = _out!.Read(buf, 0, buf.Length)) > 0) { var d = new byte[n]; Buffer.BlockCopy(buf, 0, d, 0, n); Data?.Invoke(d); }
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException) { }
            if (!_disposed) Closed?.Invoke(Tr("Kabuk kapandı."));
        }

        public void Send(byte[] data) { _in?.Write(data, 0, data.Length); _in?.Flush(); }
        public void Resize(int cols, int rows) { lock (_lock) if (_pty != IntPtr.Zero) ResizePseudoConsole(_pty, Size(cols, rows)); }

        // Ends the attached programs and, once output is drained, the read loop.
        private void ClosePty() { IntPtr p; lock (_lock) { p = _pty; _pty = IntPtr.Zero; } if (p != IntPtr.Zero) ClosePseudoConsole(p); }

        public void Dispose()
        {
            _disposed = true;
            ClosePty();
            _in?.Dispose(); _out?.Dispose();
        }

        private static int Size(int cols, int rows) => (Math.Min(rows, 9999) << 16) | Math.Min(cols, 9999);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int cb; public string? r1, desktop, title; public int x, y, w, h, cx, cy, fill, dwFlags; public short show, r2; public IntPtr r3, stdIn, stdOut, stdErr;
        }
        [StructLayout(LayoutKind.Sequential)] private struct StartupInfoEx { public StartupInfo Info; public IntPtr AttributeList; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr hProcess, hThread; public int pid, tid; }

        [DllImport("kernel32", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr sa, int size);
        [DllImport("kernel32")] private static extern int CreatePseudoConsole(int size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr pty);
        [DllImport("kernel32")] private static extern int ResizePseudoConsole(IntPtr pty, int size);
        [DllImport("kernel32")] private static extern void ClosePseudoConsole(IntPtr pty);
        [DllImport("kernel32", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr ret);
        [DllImport("kernel32")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(string? app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string dir, ref StartupInfoEx si, out ProcessInfo pi);
        [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] private static extern int WaitForSingleObject(IntPtr h, int ms);
    }
}
