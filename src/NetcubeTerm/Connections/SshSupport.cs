using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NetcubeTerm.Core;
using Renci.SshNet;
using Renci.SshNet.Common;
using Session = NetcubeTerm.Core.Session;

namespace NetcubeTerm.Connections
{
    /// <summary>The host key is not trusted yet. The caller asks the user, stores the key and connects again.</summary>
    public sealed class HostKeyException : Exception
    {
        public string HostId { get; }
        public string Fingerprint { get; }
        public string Algorithm { get; }
        public string? Known { get; }
        public HostKeyException(string hostId, string algorithm, string fingerprint, string? known)
            : base(Tr("Sunucu anahtarına güvenilmedi."))
        { HostId = hostId; Algorithm = algorithm; Fingerprint = fingerprint; Known = known; }
    }

    public static class SshSupport
    {
        /// <param name="prompt">Asks the user for an extra answer such as an OTP (text, echo) → answer. Called on a background thread.</param>
        public static ConnectionInfo CreateInfo(Session s, (string Host, int Port) at, Func<string, bool, string?> prompt)
        {
            var methods = new List<AuthenticationMethod>();
            if (s.PrivateKey.Length > 0)
            {
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(s.PrivateKey.Trim() + "\n"));
                var key = s.KeyPassphrase.Length > 0 ? new PrivateKeyFile(ms, s.KeyPassphrase) : new PrivateKeyFile(ms);
                methods.Add(new PrivateKeyAuthenticationMethod(s.Username, key));
            }
            if (s.UseAgent)
            {
                var keys = SshAgent.Keys();
                if (keys.Count > 0) methods.Add(new PrivateKeyAuthenticationMethod(s.Username, keys.ToArray<IPrivateKeySource>()));
                else if (methods.Count == 0 && s.Password.Length == 0) throw new InvalidOperationException(Tr("SSH Agent çalışmıyor ya da içinde anahtar yok."));
            }
            if (s.Password.Length > 0) methods.Add(new PasswordAuthenticationMethod(s.Username, s.Password));
            var kbd = new KeyboardInteractiveAuthenticationMethod(s.Username);
            bool passwordUsed = false;
            kbd.AuthenticationPrompt += (_, e) =>
            {
                foreach (var p in e.Prompts)
                {
                    if (!p.IsEchoed && !passwordUsed && s.Password.Length > 0) { passwordUsed = true; p.Response = s.Password; }
                    else p.Response = prompt(p.Request, p.IsEchoed) ?? "";
                }
            };
            methods.Add(kbd);
            return new ConnectionInfo(at.Host, at.Port, s.Username, methods.ToArray()) { Timeout = TimeSpan.FromSeconds(60) };
        }

        public static void Connect(BaseClient client, string id, Func<string, string?> knownFingerprint)
        {
            HostKeyException? untrusted = null;
            client.KeepAliveInterval = TimeSpan.FromSeconds(30);
            client.HostKeyReceived += (_, e) =>
            {
                var known = knownFingerprint(id);
                e.CanTrust = known == e.FingerPrintSHA256;
                if (!e.CanTrust) untrusted = new HostKeyException(id, e.HostKeyName, e.FingerPrintSHA256, known);
            };
            try { client.Connect(); }
            catch (Exception) when (untrusted != null) { throw untrusted; }
        }

        public static string Describe(Exception e)
        {
            while (e is AggregateException && e.InnerException != null) e = e.InnerException;
            return e switch
            {
                SshPassPhraseNullOrEmptyException => Tr("Özel anahtar parola korumalı; oturum ayarlarında anahtar parolasını girin."),
                SshAuthenticationException => Tr("Kimlik doğrulama başarısız: ") + e.Message,
                SshOperationTimeoutException => Tr("Zaman aşımı: ") + e.Message,
                _ => e.Message
            };
        }
    }

    public sealed class SshConnection : ITerminalConnection
    {
        private readonly Session _session;
        private readonly Action<string> _notice;
        private readonly SshClient _client;
        private ShellStream? _shell;
        private volatile bool _disposed;
        private int _closed;

        public event Action<byte[]>? Data;
        public event Action<string>? Closed;
        public bool Lost { get; private set; }

        /// <param name="client">Connected client; owned from here on.</param>
        public SshConnection(Session s, SshClient client, Action<string> notice) { _session = s; _client = client; _notice = notice; }

        private void StartTunnels()
        {
            foreach (var t in _session.Tunnels)
            {
                // Listening on this computer only: others on the network must not use the tunnel.
                ForwardedPort p = t.Kind == "D" ? new ForwardedPortDynamic("127.0.0.1", (uint)t.Listen)
                    : t.Kind == "R" ? new ForwardedPortRemote("127.0.0.1", (uint)t.Listen, t.Host, (uint)t.Port) : new ForwardedPortLocal("127.0.0.1", (uint)t.Listen, t.Host, (uint)t.Port);
                string last = "";
                p.Exception += (_, e) => { var m = SshSupport.Describe(e.Exception); if (m != last && !_disposed) _notice(TrF($"Tünel {t}: {last = m}")); };
                try { _client.AddForwardedPort(p); p.Start(); _notice(TrF($"Tünel açık: {t}")); }
                catch (Exception e) { _notice(TrF($"Tünel açılamadı: {t}: {SshSupport.Describe(e)}")); }
            }
        }

        public void Connect(int cols, int rows)
        {
            StartTunnels();
            _client.ErrorOccurred += (_, e) => { Lost = true; RaiseClosed(SshSupport.Describe(e.Exception)); };
            _shell = _client.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 0, 0, 64 * 1024);
            new System.Threading.Thread(ReadLoop) { IsBackground = true, Name = "ssh-read" }.Start();
        }

        private void ReadLoop()
        {
            var buf = new byte[64 * 1024];
            string reason = Tr("Oturum sonlandı.");
            try
            {
                int n;
                while ((n = _shell!.Read(buf, 0, buf.Length)) > 0)
                {
                    var d = new byte[n];
                    Buffer.BlockCopy(buf, 0, d, 0, n);
                    Data?.Invoke(d);
                }
            }
            catch (Exception e) { reason = SshSupport.Describe(e); Lost = true; }
            // The server ends a session by closing the channel; the connection itself is still there then.
            if (!_disposed && !_client.IsConnected) Lost = true;
            RaiseClosed(reason);
        }

        private void RaiseClosed(string reason)
        {
            if (!_disposed && System.Threading.Interlocked.Exchange(ref _closed, 1) == 0) Closed?.Invoke(reason);
        }

        public void Send(byte[] data) { var s = _shell; if (s == null) return; s.Write(data, 0, data.Length); s.Flush(); }
        public void Resize(int cols, int rows) => _shell?.ChangeWindowSize((uint)cols, (uint)rows, 0, 0);
        public void Dispose() { _disposed = true; try { _shell?.Dispose(); } catch (Exception) { } _client.Dispose(); }
    }
}
