using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace NetcubeTerm.Core
{
    public enum Protocol { Ssh, Sftp, Telnet, Serial, Rdp, Shell, Browser, Raw, Vnc, Scp } // stored as numbers: only append

    /// <summary>SSH port forwarding. L: a port here reaches Host:Port from the server. R: a port on the server reaches Host:Port from here. D: SOCKS proxy here.</summary>
    [DataContract]
    public sealed class Tunnel
    {
        [DataMember] public string Kind { get; set; } = "L";
        [DataMember] public int Listen { get; set; }
        [DataMember] public string Host { get; set; } = "";
        [DataMember] public int Port { get; set; }
        public override string ToString() => Kind == "D" ? $"SOCKS 127.0.0.1:{Listen}" : Kind == "R" ? TrF($"sunucu:{Listen} → {Host}:{Port}") : $"127.0.0.1:{Listen} → {Host}:{Port}";
    }

    /// <summary>Text kept for typing into terminals: a command, several lines or a recorded macro.</summary>
    [DataContract]
    public sealed class Snippet
    {
        [DataMember] public string Name { get; set; } = "";
        [DataMember] public string Text { get; set; } = "";
        /// <summary>Press Enter after the last line.</summary>
        [DataMember] public bool Run { get; set; } = true;
        public override string ToString() => Name;
    }

    [DataContract]
    public sealed class Session
    {
        /// <summary>Serial port value meaning "find it in Windows on every connect": USB adapters change numbers.</summary>
        /// <summary>Stored in vaults, so the same in every language; shown translated.</summary>
        public const string AutoPort = "Otomatik";

        public Session() => SetDefaults();
        // DataContract serializer skips constructors, so defaults for missing fields are set here too.
        [OnDeserializing] private void OnDeserializing(StreamingContext _) => SetDefaults();
        private void SetDefaults()
        {
            Id = Guid.NewGuid().ToString("N");
            JumpId = Tags = ""; Tunnels = new List<Tunnel>();
            Name = Host = Username = Password = Domain = PrivateKey = KeyPassphrase = Notes = "";
            SerialPort = AutoPort; BaudRate = 9600; DataBits = 8; Parity = "None"; StopBits = "One"; FlowControl = "None"; Command = "powershell.exe";
            Port = 22; LogEnabled = true; RdpClipboard = true; RdpSize = ""; RdpScale = 100;
        }

        [DataMember] public string Id { get; set; } = "";
        [DataMember] public string Name { get; set; } = "";
        [DataMember] public Protocol Protocol { get; set; }
        [DataMember] public string Host { get; set; } = "";
        [DataMember] public int Port { get; set; }
        [DataMember] public string Username { get; set; } = "";
        [DataMember] public string Password { get; set; } = "";
        [DataMember] public string Domain { get; set; } = "";
        [DataMember] public string PrivateKey { get; set; } = "";
        [DataMember] public string KeyPassphrase { get; set; } = "";
        [DataMember] public string SerialPort { get; set; } = "";
        [DataMember] public int BaudRate { get; set; }
        [DataMember] public int DataBits { get; set; }
        [DataMember] public string Parity { get; set; } = "";
        [DataMember] public string StopBits { get; set; } = "";
        [DataMember] public string FlowControl { get; set; } = "";
        [DataMember] public bool LogEnabled { get; set; }
        [DataMember] public bool RdpClipboard { get; set; }
        [DataMember] public bool RdpDrives { get; set; }
        /// <summary>"1920x1080", or empty to follow the size of the tab.</summary>
        [DataMember] public string RdpSize { get; set; } = "";
        /// <summary>Size of text and icons on the remote desktop, in percent.</summary>
        [DataMember] public int RdpScale { get; set; }
        /// <summary>Command line of a local shell session.</summary>
        [DataMember] public string Command { get; set; } = "";
        [DataMember] public string Notes { get; set; } = "";
        /// <summary>Id of the SSH session to go through; empty for a direct connection.</summary>
        [DataMember] public string JumpId { get; set; } = "";
        /// <summary>Not changed in place: copies of a session share the list.</summary>
        [DataMember] public List<Tunnel> Tunnels { get; set; } = null!;
        [DataMember] public bool UseAgent { get; set; }
        /// <summary>Separated by spaces or commas.</summary>
        [DataMember] public string Tags { get; set; } = "";
        [DataMember] public bool ViewOnly { get; set; }

        public string Endpoint => Protocol == Protocol.Serial ? $"{Tr(SerialPort)} @ {BaudRate}"
            : Protocol == Protocol.Shell ? Command : Protocol == Protocol.Browser ? Host
            : (Username.Length > 0 ? Username + "@" : "") + HostKeyId;
        public string HostKeyId => (Host.Contains(":") ? $"[{Host}]" : Host) + ":" + Port;
        public string DisplayName => Name.Length > 0 ? Name : Endpoint;

        public Session Clone() => (Session)MemberwiseClone();

        public static int DefaultPort(Protocol p) => p switch
        {
            Protocol.Telnet => 23, Protocol.Rdp => 3389, Protocol.Vnc => 5900, Protocol.Raw => 0, Protocol.Serial => 0, Protocol.Shell => 0, Protocol.Browser => 0, _ => 22
        };
    }

    [DataContract]
    public sealed class Folder
    {
        public Folder() => Init();
        [OnDeserializing] private void OnDeserializing(StreamingContext _) => Init();
        private void Init() { Name = ""; Folders = new List<Folder>(); Sessions = new List<Session>(); Expanded = true; }

        [DataMember] public string Name { get; set; } = "";
        [DataMember] public bool Expanded { get; set; }
        [DataMember] public List<Folder> Folders { get; set; } = null!;
        [DataMember] public List<Session> Sessions { get; set; } = null!;

        public Folder? ParentOf(object node)
        {
            if (node is Folder f && Folders.Contains(f) || node is Session s && Sessions.Contains(s)) return this;
            foreach (var c in Folders) if (c.ParentOf(node) is { } p) return p;
            return null;
        }

        public bool ContainsFolder(Folder other)
        {
            if (other == this) return true;
            foreach (var c in Folders) if (c.ContainsFolder(other)) return true;
            return false;
        }

        /// <summary>Moves a node under <paramref name="target"/>. Refuses to move a folder into itself.</summary>
        public bool Move(object node, Folder target)
        {
            var parent = ParentOf(node);
            if (parent == null || parent == target) return false;
            if (node is Folder f)
            {
                if (f.ContainsFolder(target)) return false;
                parent.Folders.Remove(f); target.Folders.Add(f);
            }
            else if (node is Session s) { parent.Sessions.Remove(s); target.Sessions.Add(s); }
            return true;
        }

        public IEnumerable<Session> All() => System.Linq.Enumerable.Concat(Sessions, System.Linq.Enumerable.SelectMany(Folders, f => f.All()));

        /// <summary>Copy with new ids; jump hosts inside the copy point at the copied sessions.</summary>
        public Folder DeepClone()
        {
            var ids = new Dictionary<string, string>(); var copy = Clone(ids);
            void Fix(Folder f) { foreach (var s in f.Sessions) if (ids.TryGetValue(s.JumpId, out var id)) s.JumpId = id; f.Folders.ForEach(Fix); }
            Fix(copy);
            return copy;
        }

        private Folder Clone(Dictionary<string, string> ids)
        {
            var c = new Folder { Name = Name, Expanded = Expanded };
            foreach (var f in Folders) c.Folders.Add(f.Clone(ids));
            foreach (var s in Sessions) { var n = s.Clone(); n.Id = ids[s.Id] = Guid.NewGuid().ToString("N"); c.Sessions.Add(n); }
            return c;
        }
    }

    [DataContract]
    public sealed class VaultData
    {
        public VaultData() => Init();
        [OnDeserializing] private void OnDeserializing(StreamingContext _) => Init();
        private void Init() { Root = new Folder(); KnownHosts = new Dictionary<string, string>(); FontSize = 14; ServerRoot = ""; FtpUser = "netcube"; FtpPassword = ""; Snippets = new List<Snippet>(); FontFamily = "Cascadia Mono"; Scrollback = 20000; Opacity = 100; }

        [DataMember] public Folder Root { get; set; } = null!;
        /// <summary>"host:port" → SHA-256 host key fingerprint.</summary>
        [DataMember] public Dictionary<string, string> KnownHosts { get; set; } = null!;
        [DataMember] public int FontSize { get; set; }
        /// <summary>Checks periodically whether session hosts answer.</summary>
        [DataMember] public bool MonitorHosts { get; set; }
        /// <summary>Last answer to "save this login"; the box starts that way next time.</summary>
        [DataMember] public bool SaveLogins { get; set; }
        [DataMember] public List<Snippet> Snippets { get; set; } = null!;
        [DataMember] public string FontFamily { get; set; } = "";
        /// <summary>Lines a terminal keeps.</summary>
        [DataMember] public int Scrollback { get; set; }
        /// <summary>Of the main window, in percent.</summary>
        [DataMember] public int Opacity { get; set; }
        [DataMember] public string ServerRoot { get; set; } = "";
        [DataMember] public string FtpUser { get; set; } = "";
        [DataMember] public string FtpPassword { get; set; } = "";

        public Session? FindById(string id) => System.Linq.Enumerable.FirstOrDefault(Root.All(), s => s.Id == id);

        /// <summary>The saved session a login belongs to: the same one, or for an unsaved one a match by address and user.</summary>
        public Session? FindSaved(Session s)
        {
            Session? match = null;
            foreach (var x in Root.All())
            {
                if (x.Id == s.Id) return x;
                if (match == null && x.Protocol == s.Protocol && x.Port == s.Port && x.JumpId == s.JumpId && x.Host.Equals(s.Host, StringComparison.OrdinalIgnoreCase)
                    && (x.Username.Length == 0 || x.Username == s.Username)) match = x;
            }
            return match;
        }

        /// <summary>Stores a login that worked. Returns true when a new session had to be added.</summary>
        public bool StoreLogin(Session login)
        {
            var saved = FindSaved(login);
            if (saved == null) { Root.Sessions.Add(login.Clone()); return true; }
            saved.Username = login.Username; saved.Password = login.Password;
            return false;
        }
    }
}
