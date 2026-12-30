using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NetcubeTerm.Connections;
using NetcubeTerm.Net;
using NetcubeTerm.Views;
using Xunit;

public class NetTests
{
    [Fact]
    public void RangesAndPorts()
    {
        Assert.Equal(254, NetTools.ParseRange("192.168.1.77/24").Count);
        Assert.Equal("192.168.1.1", NetTools.ParseRange("192.168.1.77/24")[0].ToString());
        Assert.Single(NetTools.ParseRange("10.0.0.1/32"));
        Assert.Equal(5, NetTools.ParseRange("10.0.0.5-9").Count);
        foreach (var bad in new[] { "", "10.0.0.0/8", "0.0.0.0/0", "10.0.0.9-5", "x/24", "1.2.3/24" }) Assert.Throws<FormatException>(() => NetTools.ParseRange(bad));
        Assert.Equal(new[] { 22, 80, 81, 82 }, NetTools.ParsePorts("80-82, 22"));
        foreach (var bad in new[] { "", "0", "70000", "5-2", "a" }) Assert.Throws<FormatException>(() => NetTools.ParsePorts(bad));
    }

    [Theory]
    [InlineData("../../x", "x")] [InlineData("/a/b.cfg", "a\\b.cfg")] [InlineData("..\\..\\x", "x")]
    [InlineData("C:\\Windows\\win.ini", null)] [InlineData("a:stream", null)] [InlineData("NUL", null)] [InlineData("com1.txt", null)] [InlineData("a/.. /x", null)]
    public void FileRootNeverEscapes(string path, string? expected)
    {
        using var t = new TempDir();
        Assert.Equal(expected == null ? null : Path.Combine(t.Path, expected), new FileRoot(t.Path).Resolve("/", path));
    }

    private static byte[] Tftp(UdpClient u, IPEndPoint to, byte[] p) { u.Send(p, p.Length, to); IPEndPoint? f = null; var r = u.Receive(ref f); to.Port = f!.Port; return r; }
    private static byte[] Req(byte op, string s) => new byte[] { 0, op }.Concat(Encoding.ASCII.GetBytes(s)).ToArray();

    [Fact]
    public void TftpSendsReceivesAndRefuses()
    {
        using var t = new TempDir();
        var body = new byte[2800]; new Random(1).NextBytes(body); File.WriteAllBytes(t.File("fw.bin"), body);
        using (var s = new TftpServer(t.Path, IPAddress.Loopback, 0, true, _ => { }))
        {
            using var u = new UdpClient(0); u.Client.ReceiveTimeout = 5000;
            var to = new IPEndPoint(IPAddress.Loopback, s.Port);
            var r = Tftp(u, to, Req(1, "fw.bin\0octet\0blksize\01400\0tsize\00\0"));
            Assert.Equal("\0\x06" + "blksize\01400\0tsize\02800\0", Encoding.ASCII.GetString(r));
            var got = new MemoryStream();
            for (byte n = 0; n < 3; n++) { r = Tftp(u, to, new byte[] { 0, 4, 0, n }); Assert.Equal(n + 1, r[3]); got.Write(r, 4, r.Length - 4); }
            Assert.Equal(4, r.Length); // an exact multiple ends with an empty block
            u.Send(new byte[] { 0, 4, 0, 3 }, 4, to);
            Assert.Equal(body, got.ToArray());

            using var w = new UdpClient(0); w.Client.ReceiveTimeout = 5000;
            to = new IPEndPoint(IPAddress.Loopback, s.Port);
            Assert.Equal(new byte[] { 0, 4, 0, 0 }, Tftp(w, to, Req(2, "run.cfg\0octet\0")));
            Assert.Equal(new byte[] { 0, 4, 0, 1 }, Tftp(w, to, new byte[] { 0, 3, 0, 1, 65, 66 }));
            Assert.Equal("AB", File.ReadAllText(t.File("run.cfg")));
        }
        using (var s = new TftpServer(t.Path, IPAddress.Loopback, 0, false, _ => { }))
        {
            using var u = new UdpClient(0); u.Client.ReceiveTimeout = 5000;
            Assert.Equal(5, Tftp(u, new IPEndPoint(IPAddress.Loopback, s.Port), Req(2, "x\0octet\0"))[1]);
            Assert.False(File.Exists(t.File("x")));
        }
    }

    [Fact]
    public void FtpTransfersNeedLoginAndRespectReadOnly()
    {
        using var t = new TempDir();
        FtpWebRequest Make(FtpServer s, string path, string method, string pw, bool passive = true)
        {
#pragma warning disable SYSLIB0014
            var r = (FtpWebRequest)WebRequest.Create($"ftp://127.0.0.1:{s.Port}/{path}");
#pragma warning restore SYSLIB0014
            r.Method = method; r.Credentials = new NetworkCredential("u", pw); r.Proxy = null; r.UsePassive = passive; r.KeepAlive = false; r.Timeout = 15000; return r;
        }
        var body = new byte[300000]; new Random(2).NextBytes(body);
        using (var s = new FtpServer(t.Path, IPAddress.Loopback, 0, "u", "gizli", true, _ => { }))
        {
            foreach (bool passive in new[] { true, false })
            {
                var up = Make(s, "a.bin", WebRequestMethods.Ftp.UploadFile, "gizli", passive);
                using (var st = up.GetRequestStream()) st.Write(body, 0, body.Length);
                up.GetResponse().Close();
                Assert.Equal(body, File.ReadAllBytes(t.File("a.bin")));
                using var resp = Make(s, "a.bin", WebRequestMethods.Ftp.DownloadFile, "gizli", passive).GetResponse();
                var ms = new MemoryStream(); resp.GetResponseStream()!.CopyTo(ms);
                Assert.Equal(body, ms.ToArray());
            }
            using (var l = new StreamReader(Make(s, "", WebRequestMethods.Ftp.ListDirectoryDetails, "gizli").GetResponse().GetResponseStream()!)) Assert.Contains("a.bin", l.ReadToEnd());
            Assert.Throws<WebException>(() => Make(s, "a.bin", WebRequestMethods.Ftp.DownloadFile, "yanlis").GetResponse());
        }
        using (var s = new FtpServer(t.Path, IPAddress.Loopback, 0, "u", "gizli", false, _ => { }))
            Assert.Throws<WebException>(() => Make(s, "a.bin", WebRequestMethods.Ftp.DeleteFile, "gizli").GetResponse());
        Assert.True(File.Exists(t.File("a.bin")));
    }

    [Fact]
    public void ShellRunsAndReportsExit()
    {
        using var c = new ShellConnection("cmd.exe");
        var output = new StringBuilder(); var closed = new ManualResetEventSlim();
        c.Data += d => { lock (output) output.Append(Encoding.UTF8.GetString(d)); };
        c.Closed += _ => closed.Set();
        c.Connect(100, 30); c.Resize(90, 20);
        c.Send(Encoding.ASCII.GetBytes("set /a 6*7*1000\r"));
        Assert.True(SpinWait.SpinUntil(() => { lock (output) return output.ToString().Contains("42000"); }, 10000), output.ToString());
        c.Send(Encoding.ASCII.GetBytes("exit\r"));
        Assert.True(closed.Wait(10000));
    }

    [Fact]
    public void OpenPortsFindsOwnListener()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port, pid = System.Diagnostics.Process.GetCurrentProcess().Id;
        Assert.Contains(NetTools.OpenPorts(), r => r.Port == port && r.Pid == pid && r.State == "Dinliyor");
        l.Stop();
    }

    [Fact]
    public void ScannedHostsBecomeSessions()
    {
        var h = new HostRow { Address = IPAddress.Parse("10.0.0.8"), Name = "FS.LOCAL" };
        Assert.Null(HostService.Best(h));
        foreach (var p in new[] { 443, 8291, 3389 }) h.Services.Add(new HostService { Host = h, Port = p });
        var s = HostService.Best(h)!.ToSession();
        Assert.Equal((NetcubeTerm.Core.Protocol.Rdp, "10.0.0.8", 3389, "FS.LOCAL"), (s.Protocol, s.Host, s.Port, s.Name));
        Assert.Equal("https://10.0.0.8/", h.Services[0].ToSession().Host);
        Assert.False(h.Services[1].CanOpen);
    }

    [Fact]
    public void EditorSendsLinesWithEnter() =>
        Assert.Equal(new[] { "conf t\r", "\r", "exit\r" }, TerminalSender.Lines("conf t\r\n\nexit\n\n").Select(b => Encoding.UTF8.GetString(b)));

    [Fact]
    public void EditorReplaceAndLineEnds()
    {
        Assert.Equal(new[] { 0, 2 }, EditorTab.Matches("aaaaa", "aa", StringComparison.Ordinal));
        Assert.Equal(new[] { 0, 3 }, EditorTab.Matches("Ab ab", "ab", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(EditorTab.Matches("a", "", StringComparison.Ordinal));
        Assert.Equal("a\r\nb\r\nc\r\n", EditorTab.WithEol("a\nb\r\nc\r", "\r\n"));
    }

    [Fact]
    public void EditorKeepsBytes()
    {
        foreach (var b in new[] { Encoding.UTF8.GetBytes("ışık\r\nx\n"), new byte[] { 0xEF, 0xBB, 0xBF, 65 }, new byte[] { 65, 0xFD, 0xF0, 10 }, new byte[] { 0xFF, 0xFE, 65, 0 } })
        { var s = EditorTab.Decode(b, out var e); Assert.Equal(b, e.GetPreamble().Concat(e.GetBytes(s)).ToArray()); }
        Assert.Throws<InvalidDataException>(() => EditorTab.Decode(new byte[] { 65, 0, 66 }, out _));
    }
}
