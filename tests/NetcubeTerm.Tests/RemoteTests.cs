using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using NetcubeTerm.Views;
using Xunit;

public class RouteTests
{
    private static Session Ssh(string name, Session? via = null) => new() { Name = name, Host = name, JumpId = via?.Id ?? "" };

    [Fact]
    public void HopsAreOutermostFirstAndLoopsAreRefused()
    {
        var d = new VaultData(); var a = Ssh("a"); var b = Ssh("b", a); var c = Ssh("c", b);
        d.Root.Sessions.AddRange(new[] { a, b, c });
        Assert.Equal(new[] { a, b }, Route.Hops(c, d));
        Assert.Empty(Route.Hops(a, d));
        a.JumpId = c.Id;
        Assert.Throws<InvalidDataException>(() => Route.Hops(c, d));
        a.JumpId = "yok";
        Assert.Throws<InvalidDataException>(() => Route.Hops(c, d));
    }

    [Fact]
    public void CopiedFolderUsesItsOwnJumpHost()
    {
        var outside = Ssh("dış"); var f = new Folder(); var sub = new Folder(); f.Folders.Add(sub);
        var jump = Ssh("j"); sub.Sessions.Add(jump); f.Sessions.Add(Ssh("s", jump)); f.Sessions.Add(Ssh("t", outside));
        var copy = f.DeepClone();
        Assert.NotEqual(jump.Id, copy.Folders[0].Sessions[0].Id);
        Assert.Equal(copy.Folders[0].Sessions[0].Id, copy.Sessions[0].JumpId);
        Assert.Equal(outside.Id, copy.Sessions[1].JumpId);
        Assert.Equal(jump.Id, f.Sessions[0].JumpId);
    }

    [Theory]
    [InlineData("L", "8080", "10.0.0.5:80", "127.0.0.1:8080 → 10.0.0.5:80")]
    [InlineData("R", "9000", "[fe80::1]:22", "sunucu:9000 → fe80::1:22")]
    [InlineData("D", "1080", "", "SOCKS 127.0.0.1:1080")]
    [InlineData("L", "8080", "10.0.0.5", null)]
    [InlineData("L", "0", "a:1", null)]
    [InlineData("L", "70000", "a:1", null)]
    [InlineData("L", "80", "a:99999", null)]
    [InlineData("L", "80", "", null)]
    public void TunnelText(string kind, string listen, string target, string? expected) => Assert.Equal(expected, TunnelsDialog.Parse(kind, listen, target)?.ToString());

    [Fact]
    public void NewFieldsHaveDefaultsInOldVaults()
    {
        var s = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(VaultData));
        var d = (VaultData)s.ReadObject(new MemoryStream(Encoding.UTF8.GetBytes("{\"Root\":{\"Sessions\":[{\"Host\":\"h\"}]}}")))!;
        var x = d.Root.Sessions[0];
        Assert.Equal("", x.JumpId); Assert.Equal("", x.Tags); Assert.Empty(x.Tunnels); Assert.Empty(d.Snippets);
        Assert.Equal(100, d.Opacity); Assert.Equal(20000, d.Scrollback); Assert.Equal("Cascadia Mono", d.FontFamily);
    }

    [Fact]
    public void QuickConnectKnowsTheNewProtocols()
    {
        Assert.Equal(5900, QuickConnect.Parse("vnc://pc1")!.Port);
        Assert.Equal(Protocol.Scp, QuickConnect.Parse("scp://admin@sw1")!.Protocol);
        Assert.Equal(7000, QuickConnect.Parse("raw://h:7000")!.Port);
        Assert.Null(QuickConnect.Parse("raw://h"));
    }

    [Theory]
    [InlineData("", "a.cfg", "a.cfg")] [InlineData("flash:", "a.cfg", "flash:a.cfg")] [InlineData("/tmp/", "a.cfg", "/tmp/a.cfg")] [InlineData("/tmp/b", "a.cfg", "/tmp/b")]
    public void ScpTarget(string remote, string file, string expected) => Assert.Equal(expected, ScpTab.Target(remote, file));
}

public class RawTests
{
    [Fact]
    public void LineEditing()
    {
        var e = new LineEditor(); byte[] echo;
        string Feed(string s) => Encoding.UTF8.GetString(e.Feed(Encoding.UTF8.GetBytes(s), out echo));
        Assert.Equal("", Feed("GEX")); Assert.Equal("", Feed("\u007f")); Assert.Equal("GET ş\r\n", Feed("T ş\r"));
        Assert.Equal("", Feed("abc\u0015")); Assert.Equal("\r\n", Feed("\r"));
        Assert.Equal("", Feed("\u001b[A")); Assert.Equal("\u0003", Feed("\u0003"));
        // A character split over two writes
        e.Feed(new byte[] { 0xC5 }, out echo); e.Feed(new byte[] { 0x9F }, out echo); Assert.Equal("ş", Encoding.UTF8.GetString(echo));
    }

    [Fact]
    public void TalksToAServerAndFixesLineEnds()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        using var c = new RawConnection("127.0.0.1", ((IPEndPoint)l.LocalEndpoint).Port);
        var got = new StringBuilder(); var closed = new ManualResetEventSlim();
        c.Data += d => { lock (got) got.Append(Encoding.ASCII.GetString(d)); }; c.Closed += _ => closed.Set();
        var server = Task.Run(() => { using var s = l.AcceptTcpClient(); var r = new StreamReader(s.GetStream()); var line = r.ReadLine(); var b = Encoding.ASCII.GetBytes("bir\niki\r\n"); s.GetStream().Write(b, 0, b.Length); return line; });
        c.Connect(80, 24); c.Send(Encoding.ASCII.GetBytes("PING\r"));
        Assert.True(server.Wait(5000)); Assert.Equal("PING", server.Result);
        Assert.True(closed.Wait(5000)); l.Stop();
        Assert.Equal("PING\r\nbir\r\niki\r\n", got.ToString());
    }
}

public class AgentTests
{
    private static byte[] F(byte[] b) => new[] { (byte)(b.Length >> 24), (byte)(b.Length >> 16), (byte)(b.Length >> 8), (byte)b.Length }.Concat(b).ToArray();
    private static byte[] F(string s) => F(Encoding.ASCII.GetBytes(s));

    [Fact]
    public void ListsKeysAndAsksForSignatures()
    {
        var rsa = F("ssh-rsa").Concat(F("n")).ToArray(); var ed = F("ssh-ed25519").Concat(F("k")).ToArray();
        byte[]? request = null;
        byte[] Agent(byte[] m)
        {
            if (m[0] == 11) return new byte[] { 12, 0, 0, 0, 2 }.Concat(F(rsa)).Concat(F("yorum")).Concat(F(ed)).Concat(F("")).ToArray();
            request = m; return new byte[] { 14 }.Concat(F("imza")).ToArray();
        }
        var keys = SshAgent.Keys(Agent);
        Assert.Equal(new[] { "rsa-sha2-512", "rsa-sha2-256", "ssh-rsa" }, keys[0].HostKeyAlgorithms.Select(k => k.Name));
        Assert.Equal("ssh-ed25519", keys[1].HostKeyAlgorithms.Single().Name);
        Assert.Equal("imza", Encoding.ASCII.GetString(keys[0].HostKeyAlgorithms.First().Sign(new byte[] { 9 })));
        Assert.Equal(new byte[] { 13 }.Concat(F(rsa)).Concat(F(new byte[] { 9 })).Concat(new byte[] { 0, 0, 0, 4 }), request);
    }

    [Fact]
    public void BrokenAnswersAreRefused()
    {
        Assert.Throws<InvalidDataException>(() => SshAgent.Keys(_ => new byte[] { 5 }));
        Assert.Throws<InvalidDataException>(() => SshAgent.Keys(_ => new byte[] { 12, 0, 0, 0, 1, 0xff, 0xff, 0xff, 0xff }));
    }
}

public class VncTests
{
    private static byte[] Hex(string h) => Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray();
    private static byte[] U16(params int[] v) => v.SelectMany(x => new[] { (byte)(x >> 8), (byte)x }).ToArray();
    private static byte[] U32(int v) => U16(v >> 16, v & 0xffff);
    private static byte[] Rect(int x, int y, int w, int h, int enc, byte[] body) => U16(x, y, w, h).Concat(U32(enc)).Concat(body).ToArray();
    private static byte[] Z(string hex) { var b = Hex(hex); return U32(b.Length).Concat(b).ToArray(); }

    /// <summary>Serves one client: 3.8, VNC password "gizli123", a 70x10 screen, then the given update.</summary>
    private static (int Port, Task Done) Serve(byte[] update, bool accept = true)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var done = Task.Run(() =>
        {
            using var c = l.AcceptTcpClient(); l.Stop(); var s = c.GetStream(); s.ReadTimeout = 5000;
            void W(byte[] b) => s.Write(b, 0, b.Length);
            byte[] R(int n) { var b = new byte[n]; for (int o = 0; o < n;) { int k = s.Read(b, o, n - o); if (k == 0) throw new EndOfStreamException(); o += k; } return b; }
            W(Encoding.ASCII.GetBytes("RFB 003.008\n")); Assert.Equal("RFB 003.008\n", Encoding.ASCII.GetString(R(12)));
            W(new byte[] { 2, 19, 2 }); Assert.Equal(2, R(1)[0]);
            var challenge = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray(); W(challenge);
            var key = Encoding.ASCII.GetBytes("gizli123").Select(b => (byte)Enumerable.Range(0, 8).Sum(i => (b >> i & 1) << 7 - i)).ToArray();
            using var des = DES.Create(); des.Mode = CipherMode.ECB; des.Padding = PaddingMode.None; des.Key = key;
            bool ok = R(16).SequenceEqual(des.CreateEncryptor().TransformFinalBlock(challenge, 0, 16));
            if (!ok || !accept) { W(U32(1).Concat(U32(5)).Concat(Encoding.ASCII.GetBytes("wrong")).ToArray()); return; }
            W(U32(0)); R(1);
            W(U16(70, 10).Concat(new byte[16]).Concat(U32(4)).Concat(Encoding.ASCII.GetBytes("test")).ToArray());
            R(20); R(4 + 5 * 4); R(10);
            W(update);
            try { while (s.ReadByte() >= 0) { } } catch (IOException) { }
        });
        return (((IPEndPoint)l.LocalEndpoint).Port, done);
    }

    [Fact]
    public void DrawsEveryEncoding()
    {
        var update = new byte[] { 0, 0 }.Concat(U16(7))
            .Concat(Rect(0, 0, 70, 3, 16, Z("789c0cc2011280200cc0b08e895810c5ff7f5672892c81ec2145520ea9724a934b942e436e99f2c82b4bbe1f0000ffff")))
            .Concat(Rect(0, 3, 3, 3, 16, Z("626260f80f840b1c1e00000000ffff")))
            .Concat(Rect(10, 3, 60, 5, 16, Z("6ae0e460ffaf03000000ffff")))
            .Concat(Rect(0, 8, 3, 2, 16, Z("6a9213e1b231d260686401000000ffff")))
            .Concat(Rect(4, 3, 2, 1, 0, new byte[] { 3, 2, 1, 0, 6, 5, 4, 0 }))
            .Concat(Rect(5, 3, 2, 1, 1, U16(4, 3)))
            .Concat(Rect(4, 5, 4, 4, 5, new byte[] { 2 | 4 | 8, 1, 0, 0, 0, 2, 0, 0, 0, 1, 0x11, 0x10 })).ToArray();
        var (port, done) = Serve(update);
        using var c = new VncClient(); var drawn = new ManualResetEventSlim(); (int, int, int, int) area = default; string? error = null;
        c.Updated += (x, y, w, h) => { area = (x, y, w, h); drawn.Set(); }; c.Closed += e => { error = e; drawn.Set(); };
        c.Connect("127.0.0.1", port, () => "gizli123"); Assert.Equal((70, 10, "test"), (c.Width, c.Height, c.Name));
        c.Start(); Assert.True(drawn.Wait(5000)); Assert.Null(error); Assert.Equal((0, 0, 70, 10), area);
        int P(int x, int y) => c.Frame[y * 70 + x];
        Assert.Equal(0x010203, P(0, 0)); Assert.Equal(0x010203, P(63, 2)); Assert.Equal(0x000009, P(64, 0)); Assert.Equal(0x110009, P(69, 2));
        Assert.Equal(new[] { 0x00ff00, 0xff0000, 0x00ff00, 0xff0000, 0x00ff00, 0xff0000 }, new[] { P(0, 3), P(1, 3), P(2, 3), P(0, 4), P(1, 4), P(2, 4) });
        Assert.Equal(0x070809, P(10, 3)); Assert.Equal(0x070809, P(69, 7));
        Assert.Equal(0x0a141e, P(0, 8)); Assert.Equal(0x28323c, P(1, 8)); Assert.Equal(0x28323c, P(2, 9));
        Assert.Equal(new[] { 0x010203, 0x010203, 0x040506 }, new[] { P(4, 3), P(5, 3), P(6, 3) });
        Assert.Equal(new[] { 1, 2, 2, 1 }, new[] { P(4, 6), P(5, 6), P(6, 6), P(7, 6) }); Assert.Equal(1, P(5, 5));
        c.Dispose(); Assert.True(done.Wait(5000));
    }

    [Fact]
    public void WrongPasswordAndBadDataAreReported()
    {
        using var a = new VncClient(); var s = Serve(new byte[0]);
        Assert.Contains("wrong", Assert.Throws<VncAuthException>(() => a.Connect("127.0.0.1", s.Port, () => "yanlis")).Message);
        using var b = new VncClient(); s = Serve(new byte[] { 0, 0 }.Concat(U16(1)).Concat(Rect(60, 0, 20, 1, 0, new byte[80])).ToArray());
        string? error = null; var closed = new ManualResetEventSlim(); b.Closed += e => { error = e; closed.Set(); };
        b.Connect("127.0.0.1", s.Port, () => "gizli123"); b.Start();
        Assert.True(closed.Wait(5000)); Assert.Contains("dışına", error);
    }

    [Theory]
    [InlineData('a', 0x61u)] [InlineData('ü', 0xfcu)] [InlineData('ş', 0x1bau)] [InlineData('İ', 0x2a9u)] [InlineData('€', 0x010020acu)]
    public void KeyCodes(char c, uint code) => Assert.Equal(code, VncClient.Keysym(c));
}

public class LogTextTests
{
    [Fact]
    public void StampsStartEveryLine()
    {
        using var t = new TempDir(); var v = Vault.Create(t.File("v.ncv"), "doğru-parola-1");
        using (var w = new SessionLogWriter(v, t.File("l"), "a", "b")) { w.Output(Encoding.UTF8.GetBytes("bir\r\nik")); w.Output(Encoding.UTF8.GetBytes("i ş\r\n")); }
        var file = Directory.GetFiles(t.File("l"))[0];
        Assert.Equal("bir\r\niki ş\r\n", SessionLogReader.ToText(v, file, false));
        var lines = SessionLogReader.ToText(v, file, true)!.Split(new[] { "\r\n" }, StringSplitOptions.None);
        Assert.Matches(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\] bir$", lines[0]); Assert.Matches(@"^\[[^\]]+\] iki ş$", lines[1]); Assert.Equal("", lines[2]);
    }

    [Fact]
    public void SnippetLines()
    {
        string J(string s, bool run) => string.Concat(TerminalSender.Lines(s, run).Select(b => Encoding.UTF8.GetString(b)));
        Assert.Equal("a\rb\r", J("a\r\nb", true)); Assert.Equal("a\rb", J("a\nb\n", false));
    }
}
