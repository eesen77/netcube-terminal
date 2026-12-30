using System;
using System.IO;
using System.Linq;
using System.Text;
using NetcubeTerm.Core;
using NetcubeTerm.Views;
using Xunit;

public class PlanTests
{
    [Fact]
    public void PlansAreEncryptedAndSurviveReopening()
    {
        using var t = new TempDir(); var v = Vault.Create(t.File("v"), "parola-aaa"); var dir = t.File("plans");
        var s = new PlanStore(v, dir); s.Load(); Assert.Empty(s.Items);
        s.Put("job_a", "{\"x\":\"gizli-parola ğ\"}"); s.Put("netcube.golden.v1", "1"); s.Put("netcube.golden.v1", "2"); s.Put("job_b", "{}"); s.Delete("job_b"); s.Delete("yok");
        Assert.Equal(2, Directory.GetFiles(dir).Length);
        foreach (var f in Directory.GetFiles(dir)) Assert.DoesNotContain("gizli", Encoding.UTF8.GetString(File.ReadAllBytes(f)));
        var again = new PlanStore(v, dir); again.Load();
        Assert.Equal("{\"x\":\"gizli-parola ğ\"}", again.Items.Single(i => i.Key == "job_a").Value); Assert.Equal("2", again.Items.Single(i => i.Key == "netcube.golden.v1").Value);
        // A cut file is skipped, not half read.
        var path = Directory.GetFiles(dir)[0]; using (var f = File.OpenWrite(path)) f.SetLength(f.Length - 5);
        again.Load(); Assert.Single(again.Items);
    }

    [Fact]
    public void PlansTravelInABackup()
    {
        using var t = new TempDir(); var a = Vault.Create(t.File("a"), "parola-aaa"); a.Save();
        new PlanStore(a, t.File("pa")).Put("job_a", "{\"ts\":1}");
        Backup.Create(t.File("a"), null, t.File("y"), null, t.File("pa"));
        var b = Vault.Create(t.File("b"), "parola-bbb");
        Assert.Equal(1, Backup.RestoreLogs(t.File("y"), Backup.Open(t.File("y"), "parola-aaa"), b, t.File("pb"), "plans"));
        var s = new PlanStore(b, t.File("pb")); s.Load(); Assert.Equal("{\"ts\":1}", s.Items.Single().Value);
    }

    [Theory]
    [InlineData("cisco", "hostname A", true)]
    [InlineData("custom", "hostname A", true)]
    [InlineData("aruba", "!Version ArubaOS-CX FL.10.13", true)]
    [InlineData("aruba", "Running configuration:\n\n; J9773A Configuration Editor; Created on release #YA.16", false)]
    [InlineData("fortigate", "config system global", false)]
    [InlineData("comware", "sysname A", false)]
    public void OnlyKnownVendorsAreAudited(string device, string text, bool ok) => Assert.Equal(ok, PlanTab.Supported(device, text));

    [Fact]
    public void NxosIsRecognised()
    {
        Assert.True(PlanTab.IsNxos("version 9.3(8)\nfeature vpc\n")); Assert.False(PlanTab.IsNxos("version 17.12\nhostname A\n"));
    }
}
