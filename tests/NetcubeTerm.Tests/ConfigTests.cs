using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using NetcubeTerm.Net;
using Xunit;

public class InheritTests
{
    private static (VaultData, Folder, Folder) Tree()
    {
        var d = new VaultData(); var a = new Folder { Name = "a", Username = "netadmin", Password = "p1", EnablePassword = "e1", Domain = "D" }; var b = new Folder { Name = "b" };
        d.Root.Folders.Add(a); a.Folders.Add(b);
        return (d, a, b);
    }

    [Fact]
    public void EmptyFieldsComeFromTheNearestFolder()
    {
        var (d, a, b) = Tree(); var s = new Session { Host = "h" }; b.Sessions.Add(s);
        var r = d.Resolve(s);
        Assert.Equal(("netadmin", "p1", "e1", "D", s.Id), (r.Username, r.Password, r.EnablePassword, r.Domain, r.Id));
        Assert.Equal("", s.Username);
        b.Username = "yerel"; b.Password = "p2";
        r = d.Resolve(s); Assert.Equal(("yerel", "p2", "e1", ""), (r.Username, r.Password, r.EnablePassword, r.Domain));
    }

    [Fact]
    public void OwnLoginAndOtherUsersKeepTheirs()
    {
        var (d, a, _) = Tree();
        Session R(Action<Session> set) { var s = new Session { Host = "h" }; set(s); a.Sessions.Add(s); return d.Resolve(s); }
        Assert.Equal("", R(s => s.Username = "root").Password);
        Assert.Equal("p1", R(s => s.Username = "netadmin").Password);
        Assert.Equal("own", R(s => s.Password = "own").Password);
        Assert.Equal("", R(s => s.UseAgent = true).Password);
        Assert.Equal("", R(s => s.PrivateKey = "k").Password);
        var vnc = R(s => s.Protocol = Protocol.Vnc); Assert.Equal(("", ""), (vnc.Username, vnc.Password));
        // Not stored anywhere: nothing to inherit.
        Assert.Equal("", d.Resolve(new Session { Host = "x" }).Username);
    }

    [Fact]
    public void JumpHostOfAFolder()
    {
        var (d, a, b) = Tree(); var jump = new Session { Name = "j", Host = "j" }; var s = new Session { Host = "h" }; a.Sessions.Add(jump); b.Sessions.Add(s); a.JumpId = jump.Id;
        Assert.Equal(jump.Id, d.Resolve(s).JumpId);
        Assert.Equal("", d.Resolve(jump).JumpId);
        Assert.Equal(new[] { jump }, NetcubeTerm.Views.Route.Hops(s, d));
        Assert.Empty(NetcubeTerm.Views.Route.Hops(jump, d));
        // The same address reached directly is another device.
        Assert.Null(d.FindSaved(new Session { Host = "h" })); Assert.Same(s, d.FindSaved(new Session { Host = "h", JumpId = jump.Id }));
        s.JumpId = Session.NoJump; Assert.Equal("", d.Resolve(s).JumpId);
        s.JumpId = ""; b.JumpId = Session.NoJump; Assert.Equal("", d.Resolve(s).JumpId);
        b.JumpId = ""; var c = a.DeepClone(); Assert.Equal(c.Sessions[0].Id, c.JumpId); Assert.Equal("p1", c.Password);
        // Serial and shell sessions never travel.
        s.Protocol = Protocol.Serial; Assert.Equal("", d.Resolve(s).JumpId);
    }

    [Fact]
    public void OldVaultsGetDefaultsAndNewFieldsAreKept()
    {
        using var t = new TempDir(); var p = Path.Combine(t.Path, "v.ncv"); var v = Vault.Create(p, "parola-123");
        Assert.Equal(15, v.Data.LockMinutes); Assert.True(v.Data.LockWithWindows); Assert.False(v.Data.CheckUpdates);
        v.Data.LockMinutes = 0; v.Data.LockWithWindows = false; v.Data.Root.Folders.Add(new Folder { Name = "f", Username = "u", Password = "p" }); v.Save();
        var o = Vault.Open(p, "parola-123").Data; Assert.Equal((0, false, "u", "p"), (o.LockMinutes, o.LockWithWindows, o.Root.Folders[0].Username, o.Root.Folders[0].Password));
        v.CheckPassword("parola-123"); Assert.Throws<WrongPasswordException>(() => v.CheckPassword("baska-parola"));
    }
}

/// <summary>A switch: asks for the login (Telnet), "enable", and pages unless told otherwise.</summary>
internal sealed class FakeSwitch : ITerminalConnection
{
    public bool Login, Enabled, HonourPaging = true; public string Password = "sw123", EnablePw = "en123", Host = "SW1", Config = "", More = " --More-- ", Erase = "\b\b\b\b\b\b\b\b\b\b          \b\b\b\b\b\b\b\b\b\b";
    public List<string> Got = new();
    private string _line = ""; private int _state; private bool _paging = true; private string[] _rest = new string[0];
    public event Action<byte[]>? Data; public event Action<string>? Closed; public bool Lost => false;
    private void W(string s) => Data?.Invoke(Encoding.UTF8.GetBytes(s));
    private string P => Host + (Enabled ? "#" : ">");
    // Answers come from another thread, in order, as from a network.
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = new();
    public FakeSwitch() => new Thread(() => { foreach (var a in _work.GetConsumingEnumerable()) a(); }) { IsBackground = true }.Start();
    public void Connect(int c, int r) => _work.Add(() => W(Login ? "\r\n*** yetkisiz giris yasak ***\r\nUsername: " : "\r\nHos geldiniz\r\n" + P));
    public void Resize(int c, int r) { }
    public void Dispose() { }
    public void Send(byte[] d) { var s = Encoding.UTF8.GetString(d); _work.Add(() => { foreach (var c in s) Key(c); }); }
    private void Page() { var n = _paging || !HonourPaging ? 10 : int.MaxValue; W(string.Concat(_rest.Take(n).Select(l => l + "\r\n"))); _rest = n == int.MaxValue ? new string[0] : _rest.Skip(n).ToArray(); W(_rest.Length > 0 ? More : P); }
    private void Key(char c)
    {
        if (_rest.Length > 0) { if (c == ' ') { W(Erase); Page(); } return; }
        if (c != '\r') { _line += c; if (!Login || _state != 1) if (_state != 3) W(c.ToString()); return; }
        var l = _line; _line = ""; W("\r\n"); Got.Add(l);
        if (Login && _state == 0) { _state = 1; W("Password: "); return; }
        if (Login && _state == 1) { if (l == Password) { _state = 2; W("\r\n" + P); } else { _state = 0; W("% Login invalid\r\n\r\nUsername: "); } return; }
        if (_state == 3) { _state = 2; if (l == EnablePw) Enabled = true; else W("% Access denied\r\n"); W(P); return; }
        if (l == "enable") { _state = 3; W("Password: "); return; }
        if (l == "terminal length 0") { _paging = false; W(P); return; }
        if (l == "show running-config" && Enabled) { _rest = Config.Split('\n'); Page(); return; }
        if (l == "exit") { Closed?.Invoke("bitti"); return; }
        W(l.Length == 0 ? P : "              ^\r\n% Invalid input detected at '^' marker.\r\n\r\n" + P);
    }
}

public class DeviceConfigTests
{
    private static readonly string Config = "hostname SW1\n!\n" + string.Join("\n", Enumerable.Range(1, 48).Select(i => $"interface Gi1/0/{i}\n description kullanıcı {i}\n switchport access vlan 10")) + "\nend";
    private static string Read(FakeSwitch s, string enable = "en123", TelnetLogin? login = null, string id = "cisco") =>
        new ConfigReader(s, DeviceProfile.Find(id, "")!, enable, login, default) { Quiet = TimeSpan.FromMilliseconds(60), Patience = TimeSpan.FromSeconds(6) }.Read();

    [Fact]
    public void ReadsOverTelnetWithLoginAndEnable()
    {
        var s = new FakeSwitch { Login = true, Config = Config };
        Assert.Equal(Config + "\n", Read(s, login: new TelnetLogin("admin", "sw123")));
        Assert.Equal(new[] { "admin", "sw123", "enable", "en123", "terminal length 0", "show running-config" }, s.Got.Take(6));
    }

    [Fact]
    public void PagersLeaveNoTrace()
    {
        foreach (var (more, erase) in new[] { (" --More-- ", new string('\b', 10) + new string(' ', 10) + new string('\b', 10)), ("--More--", "\r        \r"), ("  ---- More ----", "\x1b[16D                \x1b[16D"), ("-- MORE --, next page: Space, next line: Enter, quit: Control-C", "\r\x1b[K") })
            Assert.Equal(Config + "\n", Read(new FakeSwitch { Enabled = true, HonourPaging = false, Config = Config, More = more, Erase = erase }));
    }

    [Fact]
    public void ErrorsAreNotStoredAsConfigurations()
    {
        Assert.Throws<DeviceLoginException>(() => Read(new FakeSwitch { Login = true, Config = Config }, login: new TelnetLogin("admin", "yanlis")));
        Assert.Throws<DeviceLoginException>(() => Read(new FakeSwitch { Config = Config }, enable: ""));
        Assert.Throws<DeviceLoginException>(() => Read(new FakeSwitch { Config = Config }, enable: "yanlis"));
        Assert.Contains("Invalid input", Assert.Throws<InvalidDataException>(() => Read(new FakeSwitch { Enabled = true, Config = Config }, id: "huawei")).Message);
    }

    [Fact]
    public void WrongPasswordIsSentOnce()
    {
        var s = new FakeSwitch { Login = true, Config = Config };
        Assert.Throws<DeviceLoginException>(() => Read(s, login: new TelnetLogin("admin", "yanlis")));
        Assert.Equal(new[] { "admin", "yanlis" }, s.Got);
    }

    [Fact]
    public void TelnetLoginAnswersOnlyPrompts()
    {
        var l = new TelnetLogin("u", "p"); string? F(string s) => l.Feed(s) is { } b ? Encoding.UTF8.GetString(b) : null;
        Assert.Null(F("Last login: Mon Dec 1\r\n")); Assert.Null(F("User")); Assert.Equal("u\r", F("name: ")); Assert.Null(F("u\r\n"));
        Assert.Equal("p\r", F("Password: ")); Assert.True(l.Done);
        // A server that wants only the password.
        l = new TelnetLogin("u", "p"); Assert.Equal("p\r", F("User Access Verification\r\n\r\nPassword: "));
    }

    [Fact]
    public void CustomCommands()
    {
        var p = DeviceProfile.Find("custom", " no paging ; show config ;")!; Assert.Equal(new[] { "no paging" }, p.Setup); Assert.Equal("show config", p.Command);
        Assert.Null(DeviceProfile.Find("custom", " ; ")); Assert.Null(DeviceProfile.Find("", "")); Assert.Equal(DeviceProfile.All.Length, DeviceProfile.All.Select(x => x.Id).Distinct().Count());
    }
}

public class ConfigStoreTests
{
    [Fact]
    public void KeepsOnlyVersionsThatDiffer()
    {
        using var t = new TempDir(); var v = Vault.Create(Path.Combine(t.Path, "v"), "parola-123"); var dir = Path.Combine(t.Path, "configs"); var st = new ConfigStore(v, dir);
        var s = new Session { Name = "sw", Host = "10.0.0.1" };
        List<LogInfo> Of(Session x, Func<string, bool>? known = null) => ConfigStore.Of(x, st.List(), known ?? (_ => true));
        Assert.True(st.Add(s, "! Last configuration change at 10:00 by a\nhostname gizli-ad\nend\n", null));
        Assert.False(st.Add(s, "! Last configuration change at 11:30 by b\nhostname gizli-ad\nend\n", Of(s)[0]));
        Thread.Sleep(20); Assert.True(st.Add(s, "hostname baska\nend\n", Of(s)[0]));
        Assert.Equal(2, Of(s).Count); Assert.Equal("hostname baska\nend\n", st.Read(Of(s)[0]));
        foreach (var f in Directory.GetFiles(dir)) Assert.DoesNotContain("gizli-ad", Encoding.UTF8.GetString(File.ReadAllBytes(f)));
        // The same address under a new id: only when the old session is gone.
        var moved = new Session { Host = "10.0.0.1" }; Assert.Empty(Of(moved)); Assert.Equal(2, Of(moved, _ => false).Count);
        // Backup and restore into another vault.
        var zip = Path.Combine(t.Path, "b.ncbackup"); Backup.Create(Path.Combine(t.Path, "v"), null, zip, dir);
        var w = Vault.Create(Path.Combine(t.Path, "w"), "parola-456"); var dir2 = Path.Combine(t.Path, "c2"); Assert.Equal(2, Backup.RestoreLogs(zip, v, w, dir2, "configs"));
        var st2 = new ConfigStore(w, dir2); Assert.Equal("hostname baska\nend\n", st2.Read(st2.List()[0]));
        // A damaged file is reported.
        var last = Of(s)[0].Path; File.WriteAllBytes(last, File.ReadAllBytes(last).Take((int)new FileInfo(last).Length - 5).ToArray()); Assert.Throws<InvalidDataException>(() => st.Read(st.List().First(i => i.Path == last)));
    }

    [Fact]
    public void FortiGateSecretsDoNotCount()
    {
        Assert.True(ConfigStore.Same("set password ENC AAA=\nset x 1", "set password ENC BBB=\nset x 1")); Assert.False(ConfigStore.Same("set x 1", "set x 2"));
    }

    private static string Apply(List<DiffLine> d, char side) => string.Join("\n", d.Where(l => l.Kind == ' ' || l.Kind == side).Select(l => l.Text));

    [Fact]
    public void DiffRebuildsBothSides()
    {
        var rnd = new Random(7);
        for (int i = 0; i < 400; i++)
        {
            string[] Make() => Enumerable.Range(0, rnd.Next(1, 40)).Select(_ => "s" + (char)('a' + rnd.Next(6))).ToArray();
            var a = Make(); var b = i % 2 == 0 ? Make() : a.Where(_ => rnd.Next(5) > 0).SelectMany(x => rnd.Next(6) == 0 ? new[] { x, "yeni" } : new[] { x }).ToArray();
            var d = TextDiff.Compare(a, b);
            Assert.Equal(string.Join("\n", a), Apply(d, '-')); Assert.Equal(string.Join("\n", b), Apply(d, '+'));
        }
    }

    [Fact]
    public void DiffIsShortAndFast()
    {
        var a = Enumerable.Range(0, 20000).Select(i => "satir " + i).ToArray(); var b = a.ToList(); b[500] = "degisti"; b.Insert(15000, "eklendi"); b.RemoveAt(100);
        var w = System.Diagnostics.Stopwatch.StartNew(); var d = TextDiff.Compare(a, b.ToArray());
        Assert.Equal((2, 2), (d.Count(l => l.Kind == '+'), d.Count(l => l.Kind == '-')));
        var s = TextDiff.Shorten(d); Assert.InRange(s.Count, 20, 30); Assert.Equal('@', s[0].Kind);
        d = TextDiff.Compare(a, a.Select(x => x + "!").ToArray()); Assert.Equal(40000, d.Count); Assert.True(w.Elapsed.TotalSeconds < 5, w.Elapsed.ToString());
        Assert.DoesNotContain(TextDiff.Compare(new[] { "! Last configuration change at 1", "x" }, new[] { "! Last configuration change at 2", "x" }), l => l.Kind != ' ');
    }

    [Fact]
    public void NewerVersionIsRecognised()
    {
        Assert.Equal("0.10.0", Updates.Newer("{\"tag_name\": \"v0.10.0\"}", "0.6.0")); Assert.Null(Updates.Newer("{\"tag_name\":\"v0.6.0\"}", "0.6.0")); Assert.Null(Updates.Newer("{\"tag_name\":\"v0.5.0\"}", "0.6.0"));
        Assert.Throws<InvalidDataException>(() => Updates.Newer("{}", "0.6.0"));
    }
}
