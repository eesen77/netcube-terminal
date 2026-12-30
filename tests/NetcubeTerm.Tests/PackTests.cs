using System.Collections.Generic;
using System.IO;
using System.Linq;
using NetcubeTerm.Core;
using Xunit;

[Collection("language")]
public class PackTests
{
    [Fact]
    public void PacksAreTranslatedAndAddedOnce()
    {
        var en = Lang.English(); Assert.Empty(CommandPacks.All.SelectMany(p => p.commands).Select(c => c.name).Distinct().Where(n => !en.ContainsKey(n)));
        var to = new List<Snippet>(); int n = CommandPacks.Add("Cisco", to); Assert.Equal(to.Count, n); Assert.True(n > 10); Assert.Equal(0, CommandPacks.Add("Cisco", to));
        foreach (var p in CommandPacks.All) { var l = new List<Snippet>(); CommandPacks.Add(p.vendor, l); Assert.Equal(p.commands.Length, l.Count); Assert.All(l, s => Assert.All(SnippetFields.Find(s.Text), f => Assert.Contains(f.name, new[] { "port", "vlan", "mac", "ip", "description", "service" }))); }
        CommandPacks.Merge(to.Select(s => new Snippet { Group = s.Group, Name = s.Name, Text = s.Text }).Append(new Snippet { Name = "yeni", Text = "x" }), to); Assert.Equal(n + 1, to.Count);
    }

    [Fact]
    public void SnippetsWithoutAGroupStillLoad()
    {
        using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"Name\":\"a\",\"Text\":\"b\",\"Run\":true}"));
        var s = (Snippet)new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Snippet)).ReadObject(ms)!; Assert.Equal("", s.Group); Assert.Equal("a", s.ToString());
    }
}
