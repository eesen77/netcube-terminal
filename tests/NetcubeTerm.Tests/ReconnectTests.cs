using System;
using System.IO;
using System.Linq;
using System.Text;
using NetcubeTerm.Core;
using NetcubeTerm.Views;
using Xunit;

public class ReconnectTests
{
    private DateTime _now = new(2026, 1, 1, 12, 0, 0);
    private Reconnect New() { var r = new Reconnect(() => _now); r.Connected(); return r; }
    private static void Type(Reconnect r, string s) { foreach (var c in s) r.Typed(Encoding.UTF8.GetBytes(c.ToString())); }

    [Fact]
    public void OnlyLostConnectionsComeBack()
    {
        Assert.True(New().Wanted(true)); Assert.False(New().Wanted(false));
        foreach (var leave in new[] { "exit\r", " logout \r", "exix\bt\r", "\x04" }) { var r = New(); Type(r, leave); Assert.False(r.Wanted(true)); _now = _now.AddSeconds(30); Assert.True(r.Wanted(true)); }
        var n = New(); Type(n, "show exit\r"); Assert.True(n.Wanted(true));
    }

    [Fact]
    public void RestartedDeviceIsAwaited()
    {
        var r = New(); Type(r, "reload\r"); Type(r, "y"); Assert.True(r.Wanted(false));
        _now = _now.AddMinutes(6); Assert.False(r.Wanted(false));
        r = New(); Type(r, "reload\r"); r.Connected(); Assert.False(r.Wanted(false));
    }

    [Fact]
    public void GivesUpAfterHalfAnHour()
    {
        var r = New(); var t = Enumerable.Range(0, 100).Select(_ => r.Next()).TakeWhile(x => x != null).Select(x => x!.Value.TotalSeconds).ToList();
        Assert.Equal(new double[] { 3, 5, 10, 20, 30, 60, 60 }, t.Take(7)); Assert.InRange(t.Sum(), 1800, 1860);
        Assert.True(r.Trying); r.Stop(); Assert.False(r.Trying); Assert.Equal(3, r.Next()!.Value.TotalSeconds);
    }

    [Fact]
    public void FieldsOfACommand()
    {
        var f = SnippetFields.Find("interface {port}\n vlan {vlan=10}\n desc {açıklama 1}\nno {port}");
        Assert.Equal(new[] { ("port", ""), ("vlan", "10"), ("açıklama 1", "") }, f);
        Assert.Equal("interface Gi1/0/1\n vlan 20", SnippetFields.Fill("interface {port}\n vlan {vlan=10}", n => n == "port" ? "Gi1/0/1" : "20"));
        // Shell, awk, templates, Junos and JSON stay as they are.
        foreach (var s in new[] { "echo ${HOME}", "awk '{print $1}'", "--format '{{.Names}}'", "{{name}}", "interfaces {\n ge-0/0/0 { }\n}", "{\"a\": 1}", "x{1,3}", "{}" }) Assert.Empty(SnippetFields.Find(s));
        // A value that looks like a field is not filled again.
        Assert.Equal("{b} 2", SnippetFields.Fill("{a} {b}", n => n == "a" ? "{b}" : "2"));
        Assert.True(SnippetFields.IsSecret("yeni parola")); Assert.False(SnippetFields.IsSecret("port"));
    }

    [Fact]
    public void DailyBackupIsDueOncePerDay()
    {
        var d = new DateTime(2026, 5, 4); DateTime At(int day, int h) => d.AddDays(day).AddHours(h);
        Assert.False(ConfigJob.Due(At(0, 8), default, 9)); Assert.True(ConfigJob.Due(At(0, 9), default, 9)); Assert.False(ConfigJob.Due(At(0, 18), At(0, 9), 9));
        Assert.False(ConfigJob.Due(At(1, 8), At(0, 9), 9)); Assert.True(ConfigJob.Due(At(1, 15), At(0, 18), 9)); Assert.True(ConfigJob.Due(At(0, 0), At(-1, 5), 0));
    }

    [Fact]
    public void NewSettingsHaveDefaultsAndAreKept()
    {
        using var t = new TempDir(); var p = Path.Combine(t.Path, "v"); var v = Vault.Create(p, "parola-123"); var d = v.Data;
        Assert.True(d.Highlight && d.AutoReconnect); Assert.Equal((1, 1, 9), (d.RestoreTabs, d.Panes, d.ConfigHour));
        d.Highlight = false; d.OpenTabs.Add("sftp:x"); d.LastConfigRun = 5; d.Root.Sessions.Add(new Session { AutoConfig = true }); v.Save();
        d = Vault.Open(p, "parola-123").Data; Assert.False(d.Highlight); Assert.Equal("sftp:x", d.OpenTabs.Single()); Assert.Equal(5, d.LastConfigRun); Assert.True(d.Root.Sessions[0].AutoConfig);
    }
}
