using System;
using System.IO;
using System.Linq;
using System.Text;
using NetcubeTerm.Core;
using Xunit;

public class PlainLogTests
{
    [Fact]
    public void WritesWhatWasSeenWhateverTheChunks()
    {
        using var t = new TempDir(); var raw = Encoding.UTF8.GetBytes("\x1b]0;sw1\x07\x1b[32msw1#\x1b[0mshwo\b \b\b \bow ver\r\nSürüm: ığüş €\r\n --More-- \r          \rson satır\r\n\r\nsw1#");
        foreach (var size in new[] { 1, 2, 3, 7, 1000 })
        {
            var p = Path.Combine(t.Path, size + ".log");
            using (var l = new PlainLog(p, false, false)) for (int i = 0; i < raw.Length; i += size) l.Write(raw.Skip(i).Take(size).ToArray());
            Assert.Equal("sw1#show ver\r\nSürüm: ığüş €\r\nson satır\r\n\r\nsw1#\r\n", File.ReadAllText(p));
        }
    }

    [Fact]
    public void AppendsStampsAndIsReadableWhileOpen()
    {
        using var t = new TempDir(); var p = Path.Combine(t.Path, "yeni", "a.log"); var a = Encoding.ASCII.GetBytes("bir\r\n");
        using (var l = new PlainLog(p, false, false))
        {
            l.Write(a);
            using var r = new StreamReader(new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); Assert.Equal("bir\r\n", r.ReadToEnd());
        }
        using (var l = new PlainLog(p, true, true)) { l.Write(a); l.Write(Encoding.ASCII.GetBytes("iki\r\n")); }
        Assert.Matches(@"^bir\r\n\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\] bir\r\n\[[^\]]+\] iki\r\n$", File.ReadAllText(p));
        using (new PlainLog(p, false, false)) { } Assert.Equal(0, new FileInfo(p).Length);
        var x = new PlainLog(p, false, false); x.Dispose(); x.Write(a); x.Dispose(); Assert.Equal(0, new FileInfo(p).Length);
    }

    [Fact]
    public void AutomaticNamesAreSafeAndNew()
    {
        using var t = new TempDir(); var now = new DateTime(2026, 12, 30, 18, 5, 9); var p = PlainLog.AutomaticPath(t.Path, "admin@10.0.0.1:22 / a", now);
        Assert.Equal("admin@10.0.0.1_22 _ a-20261230-180509.log", Path.GetFileName(p)); File.WriteAllText(p, "");
        Assert.EndsWith("-180509-2.log", PlainLog.AutomaticPath(t.Path, "admin@10.0.0.1:22 / a", now));
    }
}
