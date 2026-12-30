using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using Renci.SshNet;
using Renci.SshNet.Common;
using Session = NetcubeTerm.Core.Session;

namespace NetcubeTerm.Views
{
    /// <summary>
    /// The way to a server: directly, or through one or more SSH jump hosts. Each hop is a local forwarded port
    /// on the previous one, so every protocol can use it. UI thread only.
    /// </summary>
    public sealed class Route : IDisposable
    {
        private readonly Dictionary<string, Login> _logins = new();
        private List<SshClient> _hops = new();
        private bool _disposed;

        /// <summary>Never asks anything: what is not stored or not trusted yet is an error. For jobs over many devices.</summary>
        public bool Unattended;

        /// <summary>Why the last forwarded connection failed; the target itself only sees a closed socket.</summary>
        public string? Error { get; private set; }

        /// <summary>Jump hosts of a session, outermost first.</summary>
        public static List<Session> Hops(Session s, VaultData data)
        {
            string JumpOf(Session x) => data.Resolve(x).JumpId;
            var hops = new List<Session>(); var seen = new HashSet<string> { s.Id };
            for (var id = JumpOf(s); id.Length > 0;)
            {
                var hop = data.FindById(id) ?? throw new InvalidDataException(Tr("Atlama sunucusu oturumu silinmiş. Oturum ayarından yenisini seçin."));
                if (!seen.Add(id)) throw new InvalidDataException(Tr("Atlama sunucuları birbirini gösteriyor (döngü)."));
                hops.Insert(0, hop); id = JumpOf(hop);
            }
            return hops;
        }

        /// <summary>Connects the jump hosts and returns the address to use for the session's server.</summary>
        public async Task<(string Host, int Port)> OpenAsync(Session s, Action<string>? notice = null)
        {
            Close(); Error = null;
            try
            {
                var hops = Hops(s, App.Vault.Data);
                foreach (var h in hops)
                {
                    notice?.Invoke(TrF($"{h.DisplayName} üzerinden geçiliyor…"));
                    if (!_logins.TryGetValue(h.Id, out var login)) _logins[h.Id] = login = new Login();
                    SshClient client;
                    try { client = await Dial(h, _hops.Count == 0 ? (h.Host, h.Port) : Forward(h.Host, h.Port), login, i => new SshClient(i)); }
                    catch (Exception e) when (e is not OperationCanceledException) { throw new IOException(TrF($"Atlama sunucusu \"{h.DisplayName}\": {Error ?? SshSupport.Describe(e)}"), e); }
                    _hops.Add(client);
                    if (_disposed) throw new OperationCanceledException(Tr("Sekme kapatıldı."));
                }
                return hops.Count == 0 ? (s.Host, s.Port) : Forward(s.Host, s.Port);
            }
            catch { Close(); throw; }
        }

        /// <summary>Connects an SSH based client to the session's server, asking for whatever is missing.</summary>
        public async Task<T> ConnectAsync<T>(Session s, Login login, Func<ConnectionInfo, T> make, Action<string>? notice = null) where T : BaseClient
        {
            var at = await OpenAsync(s, notice);
            try
            {
                var client = await Dial(s, at, login, make);
                if (!_disposed) return client;
                _ = Task.Run(client.Dispose);
                throw new OperationCanceledException(Tr("Sekme kapatıldı."));
            }
            catch (SshConnectionException e) when (_hops.Count > 0 && !_disposed)
            {
                // The jump host refuses the channel, which looks like a plain disconnect from here.
                Close();
                throw new IOException(Error ??= TrF($"{s.Host}:{s.Port} adresine atlama sunucusu üzerinden ulaşılamadı ya da hedef bağlantıyı kapattı. Adres, atlama sunucusunun ağından çözülebilmeli ve erişilebilmeli."), e);
            }
            catch { Close(); throw; }
        }

        private (string, int) Forward(string host, int port)
        {
            var f = new ForwardedPortLocal("127.0.0.1", 0, host, (uint)port);
            f.Exception += (_, e) => Error = SshSupport.Describe(e.Exception);
            _hops[_hops.Count - 1].AddForwardedPort(f);
            f.Start();
            return ("127.0.0.1", (int)f.BoundPort);
        }

        private async Task<T> Dial<T>(Session s, (string Host, int Port) at, Login login, Func<ConnectionInfo, T> make) where T : BaseClient
        {
            var full = Unattended ? Stored(s) : login.Get(s) ?? throw new OperationCanceledException(Tr("Bağlantı iptal edildi."));
            var ui = Application.Current.Dispatcher;
            // The same private address can be a different device behind another jump host.
            var id = full.JumpId.Length > 0 && App.Vault.Data.FindById(full.JumpId) is { } jump ? $"{s.HostKeyId} ← {jump.HostKeyId}" : s.HostKeyId;
            for (; ; )
            {
                T? client = null;
                try
                {
                    await Task.Run(() =>
                    {
                        client = make(SshSupport.CreateInfo(full, at, (text, echo) => Unattended ? null : ui.Invoke(() => Ui.Prompt(s.DisplayName, text, secret: !echo))));
                        SshSupport.Connect(client, id, TerminalTab.KnownHost);
                    });
                    login.Accepted();
                    return client!;
                }
                catch (Exception e)
                {
                    if (client != null) _ = Task.Run(client.Dispose);
                    if (Unattended && e is HostKeyException) throw new IOException(Tr("Sunucu anahtarı henüz onaylanmamış ya da değişmiş. Oturumu bir kez elle açın."), e);
                    if (e is HostKeyException k) { if (Ui.TrustHostKey(k)) continue; throw new OperationCanceledException(Tr("Sunucu anahtarı reddedildi.")); }
                    if (e is SshAuthenticationException) login.Rejected();
                    throw;
                }
            }
        }

        /// <summary>The session with its stored credentials; an error when they are incomplete.</summary>
        public static Session Stored(Session s)
        {
            var c = App.Vault.Data.Resolve(s);
            if (c.Username.Length == 0 && c.Protocol != Protocol.Telnet || c.Password.Length == 0 && c.PrivateKey.Length == 0 && !c.UseAgent)
                throw new InvalidOperationException(Tr("Kullanıcı adı ya da parola kayıtlı değil (oturumda veya klasörde)."));
            return c;
        }

        private void Close()
        {
            if (_hops.Count == 0) return;
            var old = _hops; _hops = new List<SshClient>();
            // Waits on the network.
            Task.Run(() => { foreach (var c in Enumerable.Reverse(old)) try { c.Dispose(); } catch (Exception) { } });
        }

        public void Dispose() { _disposed = true; Close(); }
    }
}
