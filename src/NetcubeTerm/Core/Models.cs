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
        public Snippet() { }
        [OnDeserializing] private void OnDeserializing(StreamingContext _) => Group = "";
        [DataMember] public string Name { get; set; } = "";
        /// <summary>Commands of one group share a menu; empty for the main one.</summary>
        [DataMember] public string Group { get; set; } = "";
        [DataMember] public string Text { get; set; } = "";
        /// <summary>Press Enter after the last line.</summary>
        [DataMember] public bool Run { get; set; } = true;
        public override string ToString() => Group.Length > 0 ? Group + "  ·  " + Name : Name;
    }

    [DataContract]
    public sealed class Session
    {
        /// <summary>Serial port value meaning "find it in Windows on every connect": USB adapters change numbers. Stored in vaults, so the same in every language; shown translated.</summary>
        public const string AutoPort = "Otomatik";

        public Session() => SetDefaults();
        // DataContract serializer skips constructors, so defaults for missing fields are set here too.
        [OnDeserializing] private void OnDeserializing(StreamingContext _) => SetDefaults();
        private void SetDefaults()
        {
            Id = Guid.NewGuid().ToString("N");
            JumpId = Tags = EnablePassword = Device = DeviceCommands = ""; Tunnels = new List<Tunnel>();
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
        /// <summary>JumpId value for a direct connection even when the folder has a jump host.</summary>
        public const string NoJump = "-";
        /// <summary>Id of the SSH session to go through; empty takes the setting of the folder.</summary>
        [DataMember] public string JumpId { get; set; } = "";
        /// <summary>Not changed in place: copies of a session share the list.</summary>
        [DataMember] public List<Tunnel> Tunnels { get; set; } = null!;
        [DataMember] public bool UseAgent { get; set; }
        /// <summary>Separated by spaces or commas.</summary>
        [DataMember] public string Tags { get; set; } = "";
        [DataMember] public bool ViewOnly { get; set; }
        /// <summary>Also listed at the top of the tree.</summary>
        [DataMember] public bool Favorite { get; set; }
        /// <summary>For the "enable" command of switches.</summary>
        [DataMember] public string EnablePassword { get; set; } = "";
        /// <summary>Id of a DeviceProfile, for configuration backups.</summary>
        [DataMember] public string Device { get; set; } = "";
        [DataMember] public string DeviceCommands { get; set; } = "";
        /// <summary>Also writes a readable, unencrypted log file.</summary>
        [DataMember] public bool PlainLog { get; set; }
        /// <summary>Part of the daily configuration backup.</summary>
        [DataMember] public bool AutoConfig { get; set; }

        /// <summary>Protocols that log in with a user name and password.</summary>
        public bool HasLogin => Protocol == Protocol.Ssh || Protocol == Protocol.Sftp || Protocol == Protocol.Scp || Protocol == Protocol.Telnet || Protocol == Protocol.Rdp;
        public bool CanJump => HasLogin || Protocol == Protocol.Vnc || Protocol == Protocol.Raw;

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
        private void Init() { Name = Username = Password = Domain = EnablePassword = JumpId = ""; Folders = new List<Folder>(); Sessions = new List<Session>(); Expanded = true; }

        [DataMember] public string Name { get; set; } = "";
        [DataMember] public bool Expanded { get; set; }
        // Used by sessions below that leave these empty.
        [DataMember] public string Username { get; set; } = "";
        [DataMember] public string Password { get; set; } = "";
        [DataMember] public string Domain { get; set; } = "";
        [DataMember] public string EnablePassword { get; set; } = "";
        [DataMember] public string JumpId { get; set; } = "";
        [DataMember] public List<Folder> Folders { get; set; } = null!;
        [DataMember] public List<Session> Sessions { get; set; } = null!;

        /// <summary>Folders around a session, innermost first; empty for a session that is not stored. By id, because tabs keep older copies.</summary>
        public List<Folder> PathTo(string sessionId)
        {
            foreach (var s in Sessions) if (s.Id == sessionId) return new List<Folder> { this };
            foreach (var f in Folders) { var p = f.PathTo(sessionId); if (p.Count > 0) { p.Add(this); return p; } }
            return new List<Folder>();
        }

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
            void Fix(Folder f) { foreach (var s in f.Sessions) if (ids.TryGetValue(s.JumpId, out var id)) s.JumpId = id; if (ids.TryGetValue(f.JumpId, out var own)) f.JumpId = own; f.Folders.ForEach(Fix); }
            Fix(copy);
            return copy;
        }

        private Folder Clone(Dictionary<string, string> ids)
        {
            var c = new Folder { Name = Name, Expanded = Expanded, Username = Username, Password = Password, Domain = Domain, EnablePassword = EnablePassword, JumpId = JumpId };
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
        private void Init() { Root = new Folder(); KnownHosts = new Dictionary<string, string>(); FontSize = 14; ServerRoot = ""; FtpUser = "netcube"; FtpPassword = ""; Snippets = new List<Snippet>(); FontFamily = "Cascadia Mono"; Scrollback = 20000; Opacity = 100; LockMinutes = 15; LockWithWindows = true; Highlight = AutoReconnect = true; RestoreTabs = 1; OpenTabs = new List<string>(); Panes = 1; ConfigHour = 9; LastConfigResult = PlainLogDir = ""; }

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
        /// <summary>Idle minutes before the application locks; 0 is never.</summary>
        [DataMember] public int LockMinutes { get; set; }
        [DataMember] public bool LockWithWindows { get; set; }
        /// <summary>Colours words such as "down" and addresses in terminals.</summary>
        [DataMember] public bool Highlight { get; set; }
        [DataMember] public bool AutoReconnect { get; set; }
        /// <summary>0: start empty, 1: show the last tabs without connecting, 2: connect them too.</summary>
        [DataMember] public int RestoreTabs { get; set; }
        /// <summary>"kind:session id" of each open tab, in order.</summary>
        [DataMember] public List<string> OpenTabs { get; set; } = null!;
        [DataMember] public int Panes { get; set; }
        /// <summary>Hour of the day after which the daily configuration backup runs.</summary>
        [DataMember] public int ConfigHour { get; set; }
        [DataMember] public long LastConfigRun { get; set; }
        [DataMember] public string LastConfigResult { get; set; } = "";
        /// <summary>Folder for readable logs; empty for the one in Documents.</summary>
        [DataMember] public string PlainLogDir { get; set; } = "";
        [DataMember] public bool PlainLogStamps { get; set; }
        [DataMember] public bool CheckUpdates { get; set; }
        [DataMember] public long LastUpdateCheck { get; set; }
        [DataMember] public string ServerRoot { get; set; } = "";
        [DataMember] public string FtpUser { get; set; } = "";
        [DataMember] public string FtpPassword { get; set; } = "";

        public Session? FindById(string id) => System.Linq.Enumerable.FirstOrDefault(Root.All(), s => s.Id == id);

        /// <summary>Copy with everything the session takes from its folders filled in.</summary>
        public Session Resolve(Session s) => Resolve(s, Root.PathTo(s.Id));

        public static Session Resolve(Session s, List<Folder> path)
        {
            var c = s.Clone();
            if (c.HasLogin)
            {
                var from = path.Find(f => f.Username.Length > 0);
                if (from != null && (c.Username.Length == 0 || c.Username == from.Username))
                {
                    // A folder password belongs to the folder's user only.
                    if (c.Password.Length == 0 && c.PrivateKey.Length == 0 && !c.UseAgent) c.Password = from.Password;
                    c.Username = from.Username;
                    if (c.Domain.Length == 0) c.Domain = from.Domain;
                }
                if (c.EnablePassword.Length == 0) c.EnablePassword = path.Find(f => f.EnablePassword.Length > 0)?.EnablePassword ?? "";
            }
            // The jump host of a folder usually lives in that folder; it must not go through itself.
            if (!c.CanJump || c.JumpId == Session.NoJump) c.JumpId = "";
            else if (c.JumpId.Length == 0) c.JumpId = path.Find(f => f.JumpId.Length > 0 && f.JumpId != c.Id)?.JumpId ?? "";
            if (c.JumpId == Session.NoJump) c.JumpId = "";
            return c;
        }

        /// <summary>The saved session a login belongs to: the same one, or for an unsaved one a match by address and user.</summary>
        public Session? FindSaved(Session s)
        {
            Session? match = null;
            foreach (var x in Root.All())
            {
                if (x.Id == s.Id) return x;
                if (match == null && x.Protocol == s.Protocol && x.Port == s.Port && x.Host.Equals(s.Host, StringComparison.OrdinalIgnoreCase)
                    && (x.Username.Length == 0 || x.Username == s.Username) && Resolve(x).JumpId == s.JumpId) match = x;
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
