using System;
using System.IO;
using System.Linq;
using System.Text;
using NetcubeTerm.Connections;
using NetcubeTerm.Core;
using NetcubeTerm.Views;
using static NetcubeTerm.Core.Lang;
using Xunit;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nct-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string n) => System.IO.Path.Combine(Path, n);
    public void Dispose() => Directory.Delete(Path, true);
}

public class VaultTests
{
    private const string Pw = "doğru-parola-1";

    [Fact]
    public void RoundTripKeepsTreeAndLeaksNothing()
    {
        using var t = new TempDir(); var p = t.File("v.ncv");
        var v = Vault.Create(p, Pw);
        var f = new Folder { Name = "Müşteri Ğ" };
        f.Sessions.Add(new Session { Name = "core-sw", Host = "10.9.8.7", Username = "admin", Password = "s3cret-ş", LogEnabled = false });
        v.Data.Root.Folders.Add(f); v.Data.KnownHosts["h:22"] = "fp";
        v.Save();
        var o = Vault.Open(p, Pw).Data;
        var s = o.Root.Folders.Single().Sessions.Single();
        Assert.Equal("Müşteri Ğ", o.Root.Folders[0].Name);
        Assert.Equal("s3cret-ş", s.Password); Assert.False(s.LogEnabled); Assert.Equal("fp", o.KnownHosts["h:22"]);
        foreach (var file in Directory.GetFiles(t.Path))
        {
            var raw = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            foreach (var secret in new[] { "10.9.8.7", "admin", "s3cret", "core-sw" }) Assert.DoesNotContain(secret, raw);
        }
    }

    [Fact]
    public void WrongPasswordIsRejected()
    {
        using var t = new TempDir(); Vault.Create(t.File("v"), Pw);
        Assert.Throws<WrongPasswordException>(() => Vault.Open(t.File("v"), "yanlış-parola"));
    }

    [Theory]
    [InlineData(25)]   // salt
    [InlineData(50)]   // wrapped key
    [InlineData(-1)]   // content
    public void TamperingIsDetected(int offset)
    {
        using var t = new TempDir(); var p = t.File("v"); Vault.Create(p, Pw);
        var b = File.ReadAllBytes(p); b[offset < 0 ? b.Length + offset : offset] ^= 1; File.WriteAllBytes(p, b);
        Assert.ThrowsAny<Exception>(() => Vault.Open(p, Pw));
    }

    [Fact]
    public void ChangingPasswordKeepsLogsAndDropsOldPassword()
    {
        using var t = new TempDir(); var p = t.File("v"); var v = Vault.Create(p, Pw); v.Save();
        using (var w = new SessionLogWriter(v, t.File("logs"), "a", "b")) w.Output(Encoding.UTF8.GetBytes("merhaba"));
        Assert.Throws<WrongPasswordException>(() => v.ChangePassword("yanlış", "yeni-parola-2"));
        v.ChangePassword(Pw, "yeni-parola-2");
        Assert.Throws<WrongPasswordException>(() => Vault.Open(p, Pw));
        Assert.False(File.Exists(p + ".bak"));
        Assert.Equal("merhaba", LogTests.Text(Vault.Open(p, "yeni-parola-2"), Directory.GetFiles(t.File("logs")).Single()));
    }
}

public class LogTests
{
    internal static string Text(Vault v, string path) =>
        string.Concat(SessionLogReader.Read(v, path).Where(r => r.Type == LogRecordType.Output).Select(r => Encoding.UTF8.GetString(r.Data)));

    [Fact]
    public void EncryptsListsAndDetectsTruncationAndTampering()
    {
        using var t = new TempDir(); var v = Vault.Create(t.File("v"), "parola-123"); var dir = t.File("logs");
        using (var w = new SessionLogWriter(v, dir, "Router Ş", "admin@r1:22"))
        { w.Resize(120, 40); w.Output(Encoding.UTF8.GetBytes("show run")); w.Resize(80, 24); w.Output(Encoding.UTF8.GetBytes(" GIZLI")); }
        var path = Directory.GetFiles(dir).Single();
        var info = SessionLogReader.List(v, dir).Single();
        Assert.Equal("Router Ş", info.Name); Assert.Equal("admin@r1:22", info.Endpoint);
        Assert.Equal("show run GIZLI", Text(v, path));
        Assert.Equal(LogRecordType.End, SessionLogReader.Read(v, path).Last().Type);
        var raw = File.ReadAllBytes(path);
        Assert.DoesNotContain("GIZLI", Encoding.UTF8.GetString(raw));

        File.WriteAllBytes(path, raw.Take(raw.Length - 5).ToArray());
        Assert.NotEqual(LogRecordType.End, SessionLogReader.Read(v, path).Last().Type);
        raw[raw.Length / 2] ^= 1; File.WriteAllBytes(path, raw);
        Assert.NotEqual(LogRecordType.End, SessionLogReader.Read(v, path).Last().Type);
    }

    [Fact]
    public void StripAnsiLeavesPlainText() =>
        Assert.Equal("root@h:~$ ls\r\nx", SessionLogReader.StripAnsi("\x1b]0;title\x07\x1b[01;32mroot@h\x1b[0m:~$ ls\r\n\x1b[?2004lx"));
}

public class ParserTests
{
    [Theory]
    [InlineData("10.0.0.1", Protocol.Ssh, "", "10.0.0.1", 22)]
    [InlineData("root@srv:2222", Protocol.Ssh, "root", "srv", 2222)]
    [InlineData("telnet://sw1", Protocol.Telnet, "", "sw1", 23)]
    [InlineData("ssh admin@fw", Protocol.Ssh, "admin", "fw", 22)]
    [InlineData("rdp://adm@[fe80::1]:3390", Protocol.Rdp, "adm", "fe80::1", 3390)]
    public void QuickConnectParses(string text, Protocol p, string user, string host, int port)
    {
        var s = QuickConnect.Parse(text)!;
        Assert.Equal((p, user, host, port), (s.Protocol, s.Username, s.Host, s.Port));
    }

    [Theory]
    [InlineData("")] [InlineData("ftp://x")] [InlineData("h:99999")] [InlineData("a b c")]
    public void QuickConnectRejects(string text) => Assert.Null(QuickConnect.Parse(text));

    [Fact]
    public void QuickConnectParsesSerial()
    {
        var s = QuickConnect.Parse("com3:115200")!;
        Assert.Equal((Protocol.Serial, "COM3", 115200), (s.Protocol, s.SerialPort, s.BaudRate));
        Assert.Equal(9600, QuickConnect.Parse("COM12")!.BaudRate);
        s = QuickConnect.Parse("com:115200")!;
        Assert.Equal((Protocol.Serial, Session.AutoPort, 115200), (s.Protocol, s.SerialPort, s.BaudRate));
    }

    [Fact]
    public void AutomaticPortIgnoresBluetooth()
    {
        var ports = new System.Collections.Generic.List<(string port, string device)> { ("COM3", "Bluetooth bağlantısı üzerinden Standart Seri"), ("COM7", "USB Serial Port"), ("COM9", "") };
        Assert.Equal(new[] { "COM7", "COM9" }, SerialConnection.Candidates(ports).Select(p => p.port));
    }

    [Fact]
    public void FolderCannotMoveIntoItself()
    {
        var root = new Folder(); var a = new Folder { Name = "a" }; var b = new Folder { Name = "b" };
        root.Folders.Add(a); a.Folders.Add(b);
        Assert.False(root.Move(a, b)); Assert.False(root.Move(a, a));
        Assert.True(root.Move(b, root)); Assert.Equal(2, root.Folders.Count); Assert.Empty(a.Folders);
    }

    [Fact]
    public void TelnetNegotiatesAcrossSplitPackets()
    {
        var p = new TelnetParser(255, 24);
        var input = new byte[] { (byte)'A', 255, 253, 31, 255, 251, 1, 255, 255, (byte)'B', 255, 253, 99 };
        var data = new MemoryStream(); var reply = new MemoryStream();
        foreach (var b in input) { var d = p.Feed(new[] { b }, 1, out var r); data.Write(d, 0, d.Length); reply.Write(r, 0, r.Length); }
        Assert.Equal(new byte[] { (byte)'A', 255, (byte)'B' }, data.ToArray());
        Assert.Equal(new byte[] { 255, 251, 31, 255, 250, 31, 0, 255, 255, 0, 24, 255, 240, 255, 253, 1, 255, 252, 99 }, reply.ToArray());
        p.Feed(new byte[] { 255, 251, 1 }, 3, out var again);
        Assert.Empty(again);
        Assert.Equal(new byte[] { 13, 0, 255, 255 }, p.Encode(new byte[] { 13, 255 }));
    }

    [Theory]
    [InlineData("..", "_")] [InlineData("../../x", ".._.._x")] [InlineData("a:b\\c", "a_b_c")]
    public void RemoteNamesStayInFolder(string name, string safe) => Assert.Equal(safe, SftpTab.SafeName(name));
}

/// <summary>The language is global, so nothing else may run beside its tests.</summary>
[CollectionDefinition("language", DisableParallelization = true)]
public class LanguageCollection { }

[Collection("language")]
public class LanguageTests
{
    /// <summary>Every Tr/TrF text in the source, with the keys of interpolated ones left to the placeholder check.</summary>
    [Fact]
    public void EverythingIsTranslated()
    {
        var en = Lang.English();
        foreach (var p in en)
        {
            string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{(\d)").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));
            Assert.Equal(Holes(p.Key), Holes(p.Value));
        }
        var dir = AppDomain.CurrentDomain.BaseDirectory;
        while (!Directory.Exists(System.IO.Path.Combine(dir, "src"))) dir = System.IO.Path.GetDirectoryName(dir)!;
        var missing = Directory.GetFiles(System.IO.Path.Combine(dir, "src", "NetcubeTerm"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(@"\obj\") && !f.Contains(@"\bin\"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\\bTr\\(\"((?:[^\"\\\\]|\\\\.)*)\"\\)|\\{v:Tr '((?:[^'\\\\]|\\\\.)*)'\\}").Cast<System.Text.RegularExpressions.Match>())
            .Select(m => (m.Groups[1].Value + m.Groups[2].Value).Replace("\\\"", "\"").Replace("\\'", "'").Replace("\\n", "\n").Replace("\\r", "\r").Replace("\\x1b", "\x1b"))
            .Where(k => !en.ContainsKey(k)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void ChoiceIsKept()
    {
        using var t = new TempDir();
        try
        {
            Lang.Save(t.Path, "en"); Lang.Load(t.Path);
            Assert.Equal("Save", Tr("Kaydet")); Assert.Equal("Delete \"x\"?", TrF($"\"{"x"}\" silinsin mi?")); Assert.Equal("80%", Percent(80));
        }
        finally { Lang.Save(t.Path, "tr"); Lang.Load(t.Path); }
        Assert.Equal("Kaydet", Tr("Kaydet")); Assert.Equal("%80", Percent(80));
    }
}
