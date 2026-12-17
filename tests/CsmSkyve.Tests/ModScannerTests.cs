using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class ModScannerTests
{
    private static void WriteManifest(string dir, string json) => File.WriteAllText(System.IO.Path.Combine(dir, "mod.json"), json);

    [Fact]
    public void Scan_ReadsWorkshopLocalAndDisabledRoundtrip()
    {
        using var tmp = new TempDir();
        string game = tmp.Path;
        string ws = tmp.Sub("workshop", "content", "2828020", "12345");
        string local = tmp.Sub("Mods", "MyLocalMod");
        string mods = tmp.Sub("Mods");
        WriteManifest(ws, """{"id":"csm.smarttraffic","name":"Smart Traffic","author":"A","version":"1.2","dllFiles":["a.dll"],"csmpkgFiles":["b.csmpkg"]}""");
        WriteManifest(local, """{"id":"csm.localmod","name":"Local Mod","author":"B","version":"2.0"}""");
        File.WriteAllText(System.IO.Path.Combine(mods, "disabled.txt"), "ws:12345\nlocal:MyLocalMod\n");

        var result = ModScanner.Scan(game);
        Assert.Equal(2, result.Mods.Count);
        var workshop = Assert.Single(result.Mods, m => m.Source == ModSource.Workshop);
        Assert.Equal("csm.smarttraffic", workshop.Id);
        Assert.Equal("12345", workshop.WorkshopId);
        Assert.Equal("Smart Traffic", workshop.Name);
        Assert.Equal("A", workshop.Author);
        Assert.Equal("1.2", workshop.Version);
        Assert.Contains("a.dll", workshop.DllFiles);
        Assert.Contains("b.csmpkg", workshop.CsmpkgFiles);
        Assert.False(workshop.Enabled);
        var localMod = Assert.Single(result.Mods, m => m.Source == ModSource.Local);
        Assert.False(localMod.Enabled);
        Assert.Contains("ws:12345", result.DisabledEntries);
        Assert.Contains("local:MyLocalMod", result.DisabledEntries);
    }

    [Fact]
    public void Scan_EnabledWhenDisabledFileAbsent()
    {
        using var tmp = new TempDir();
        string local = tmp.Sub("Mods", "EnabledMod");
        WriteManifest(local, """{"id":"csm.enabled","name":"Enabled"}""");
        var result = ModScanner.Scan(tmp.Path);
        var mod = Assert.Single(result.Mods);
        Assert.True(mod.Enabled);
        Assert.Empty(ModScanner.DisabledKeysFor(result.Mods));
    }

    [Fact]
    public void Scan_HandlesMalformedManifest()
    {
        using var tmp = new TempDir();
        string local = tmp.Sub("Mods", "BrokenMod");
        WriteManifest(local, "{not json");
        var result = ModScanner.Scan(tmp.Path);
        var mod = Assert.Single(result.Mods);
        Assert.Equal("local:BrokenMod", mod.Id);
    }
}
