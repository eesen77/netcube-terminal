using System;
using System.IO;
using System.Linq;
using System.Text;
using NetcubeTerm.Core;
using Xunit;

public class BackupTests
{
    [Fact]
    public void BackupRestoresIntoAnotherVaultWithLogs()
    {
        using var t = new TempDir();
        var a = Vault.Create(t.File("a"), "parola-aaa"); a.Data.Root.Sessions.Add(new Session { Name = "x", Password = "p" }); a.Save();
        using (var w = new SessionLogWriter(a, t.File("la"), "oturum", "h")) w.Output(Encoding.UTF8.GetBytes("çıktı"));
        Backup.Create(t.File("a"), t.File("la"), t.File("y.ncbackup"));
        Assert.Throws<WrongPasswordException>(() => Backup.Open(t.File("y.ncbackup"), "yanlis-parola"));
        var back = Backup.Open(t.File("y.ncbackup"), "parola-aaa");
        Assert.Equal("p", back.Data.Root.Sessions.Single().Password);
        var b = Vault.Create(t.File("b"), "parola-bbb");
        foreach (var (target, dir) in new[] { (a, "l1"), (b, "l2") })
        {
            Assert.Equal(1, Backup.RestoreLogs(t.File("y.ncbackup"), back, target, t.File(dir)));
            Assert.Equal(0, Backup.RestoreLogs(t.File("y.ncbackup"), back, target, t.File(dir)));
            var log = SessionLogReader.List(target, t.File(dir)).Single();
            Assert.Equal("oturum", log.Name); Assert.Equal("çıktı", LogTests.Text(target, log.Path));
            Assert.Equal(LogRecordType.End, SessionLogReader.Read(target, log.Path).Last().Type);
        }
        File.WriteAllText(t.File("bozuk"), "PK degil");
        Assert.ThrowsAny<Exception>(() => Backup.Open(t.File("bozuk"), "parola-aaa"));
    }

    [Fact]
    public void AutomaticKeepsTenAndDropsOldPasswords()
    {
        using var t = new TempDir(); var v = Vault.Create(t.File("v"), "parola-aaa"); var dir = t.File("b");
        Directory.CreateDirectory(dir);
        for (int i = 10; i < 25; i++) File.WriteAllText(Path.Combine(dir, $"oto-202001{i}.ncbackup"), "");
        File.WriteAllText(Path.Combine(dir, "benim.ncbackup"), "");
        Backup.Automatic(t.File("v"), dir);
        Assert.Equal(10, Directory.GetFiles(dir, "oto-*").Length);
        v.ChangePassword("parola-aaa", "parola-bbb");
        Backup.Automatic(t.File("v"), dir, true);
        Backup.Open(Directory.GetFiles(dir, "oto-*").Single(), "parola-bbb");
        Assert.True(File.Exists(Path.Combine(dir, "benim.ncbackup")));
    }

    [Fact]
    public void LoginIsStoredInTheRightSession()
    {
        var d = new VaultData(); var f = new Folder(); d.Root.Folders.Add(f);
        var a = new Session { Host = "h", Name = "a", Notes = "n" }; var b = new Session { Host = "h", Username = "root" }; f.Sessions.Add(b); f.Sessions.Add(a);
        var login = a.Clone(); login.Username = "ali"; login.Password = "p1";
        Assert.False(d.StoreLogin(login)); Assert.Equal(("ali", "p1", "n", ""), (a.Username, a.Password, a.Notes, b.Password));
        Assert.False(d.StoreLogin(new Session { Host = "H", Username = "root", Password = "p2" })); Assert.Equal("p2", b.Password);
        Assert.True(d.StoreLogin(new Session { Host = "h", Username = "veli", Password = "p3" })); Assert.Equal("p3", d.Root.Sessions.Single().Password);
        Assert.Equal("p1", a.Password);
    }

    [Fact]
    public void ImportsMobaXterm()
    {
        var ini = "[Bookmarks]\r\nSubRep=\r\nImgNum=42\r\nkök=#109#0%10.0.0.1%2222%root%%-1%-1%%#MobaFont%10%0#0#not __DIEZE__1#-1\r\n[Bookmarks_1]\r\nSubRep=Müşteri\\Şube\r\nImgNum=41\r\n" +
            "fs= #91#4%10.0.0.8%3389%DOM\\ali%0%0#x#0# #-1\r\nsw=;  logout#98#1%10.0.0.2%23%%%2#x#0# #-1\r\nv= #128#5%10.0.0.3%5900%-1#x#0# #-1\r\nk= #131#8%-2%100#x#0# #-1\r\nd= #109#0%h%22%<default>%#x\r\n=#109#0%adsiz%22%%#x\r\n[Misc]\r\nz=#109#0%hayir%22%#x\r\n";
        foreach (var enc in new[] { (Encoding)new UTF8Encoding(false), Encoding.GetEncoding(1254) })
        {
            if (enc is not UTF8Encoding && Encoding.Default.CodePage != 1254) continue;
            var r = MobaXtermImporter.Parse(enc.GetBytes(ini));
            Assert.Equal(6, r.Imported); Assert.Equal("v (VNC)", r.Skipped.Single());
            var s = r.Root.Sessions.Single();
            Assert.Equal(("kök", "10.0.0.1", 2222, "root", "not #1"), (s.Name, s.Host, s.Port, s.Username, s.Notes));
            var f = r.Root.Folders.Single(x => x.Name == "Müşteri").Folders.Single(x => x.Name == "Şube");
            Assert.Equal((Protocol.Rdp, "DOM", "ali"), (f.Sessions[0].Protocol, f.Sessions[0].Domain, f.Sessions[0].Username));
            Assert.Equal((Protocol.Telnet, 23), (f.Sessions[1].Protocol, f.Sessions[1].Port));
            Assert.Equal(Session.AutoPort, f.Sessions[2].SerialPort); Assert.Equal("", f.Sessions[3].Username); Assert.Equal("adsiz", f.Sessions[4].Name);
        }
        Assert.Throws<InvalidDataException>(() => MobaXtermImporter.Parse(Encoding.UTF8.GetBytes("[x]\na=b")));
    }

    private static string Encrypt(string text, string pw)
    {
        byte[] salt = CryptoBox.Random(16), nonce = CryptoBox.Random(16);
        using var k = new System.Security.Cryptography.Rfc2898DeriveBytes(Encoding.ASCII.GetBytes(pw), salt, 1000);
        return Convert.ToBase64String(salt.Concat(nonce).Concat(CryptoBox.Seal(k.GetBytes(32), nonce, Encoding.UTF8.GetBytes(text), salt)).ToArray());
    }

    [Fact]
    public void ImportsMRemoteWithInheritanceAndPasswords()
    {
        foreach (var pw in new[] { "mR3m", "ozel1" })
            foreach (bool full in new[] { false, true })
            {
                var nodes = $"<Node Name='Müşteri' Type='Container' Username='ortak' Password='{Encrypt("sır", pw)}' Domain='D' Port='3389' Protocol='RDP'>" +
                    "<Node Name='fs' Type='Connection' Hostname='10.0.0.8' Protocol='RDP' Port='3390' InheritUsername='true' InheritPassword='true' InheritDomain='True' InheritPort='false'/>" +
                    $"<Node Name='web' Type='Connection' Hostname='fw' Protocol='HTTPS' Port='8443' Username='' Password=''/><Node Name='v' Type='Connection' Hostname='h' Protocol='VNC' Port='1'/></Node>";
                var xml = $"<?xml version='1.0' encoding='utf-8'?><mrng:Connections xmlns:mrng='http://mremoteng.org' Name='Connections' EncryptionEngine='AES' BlockCipherMode='GCM' KdfIterations='1000' FullFileEncryption='{full}' Protected='{Encrypt("ThisIsProtected", pw)}' ConfVersion='2.6'>{(full ? Encrypt(nodes, pw) : nodes)}</mrng:Connections>";
                var r = MRemoteImporter.Parse(Encoding.UTF8.GetBytes(xml), pw);
                var f = r.Root.Folders.Single(); var s = f.Sessions[0];
                Assert.Equal((2, "v (VNC)"), (r.Imported, r.Skipped.Single()));
                Assert.Equal(("ortak", "sır", "D", 3390), (s.Username, s.Password, s.Domain, s.Port));
                Assert.Equal("https://fw:8443", f.Sessions[1].Host);
                Assert.Throws<WrongPasswordException>(() => MRemoteImporter.Parse(Encoding.UTF8.GetBytes(xml), "baska"));
            }
        Assert.Throws<InvalidDataException>(() => MRemoteImporter.Parse(Encoding.UTF8.GetBytes("<a/>"), "mR3m"));
    }
}
