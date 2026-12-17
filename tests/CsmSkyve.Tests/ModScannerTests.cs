using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class ModScannerTests
{
    // Isolated scans must never pick up the host's real Steam Workshop content.
    private static ModScanResult ScanIsolated(string gameDir, string? workshopDir = null) =>
        ModScanner.Scan(gameDir, workshopDir, discoverSteam: false);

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

        var result = ScanIsolated(game);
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
        var result = ScanIsolated(tmp.Path);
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
        var result = ScanIsolated(tmp.Path);
        var mod = Assert.Single(result.Mods);
        Assert.Equal("local:BrokenMod", mod.Id);
    }


    [Fact]
    public void Scan_WorkshopDirOverride_DiscoversWorkshopModsAndCleanWsDisabledMatch()
    {
        using var tmp = new TempDir();
        string game = tmp.Sub("game");
        string ws = tmp.Sub("steam", "workshop", "content", "2828020", "3854078739");
        WriteManifest(ws, """{"id":"csm.workshopmod","name":"WS Mod"}""");
        string local = tmp.Sub("game", "Mods", "LocalMod");
        WriteManifest(local, """{"id":"csm.localmod","name":"Local"}""");
        File.WriteAllText(tmp.Sub("game", "Mods") + System.IO.Path.DirectorySeparatorChar + "disabled.txt", "ws:3854078739\nlocal:csm.localmod\n");

        var result = ScanIsolated(game, tmp.Sub("steam", "workshop", "content", "2828020"));
        Assert.Single(result.WorkshopDirs);
        var workshop = Assert.Single(result.Mods, m => m.Source == ModSource.Workshop);
        Assert.Equal("3854078739", workshop.WorkshopId);
        Assert.False(workshop.Enabled);
        var localMod = Assert.Single(result.Mods, m => m.Source == ModSource.Local);
        Assert.False(localMod.Enabled);
    }

    [Fact]
    public void Scan_MatchesBareWorkshopIdDisabledEntry()
    {
        using var tmp = new TempDir();
        string game = tmp.Sub("game");
        string ws = tmp.Sub("game", "workshop", "content", "2828020", "1234567890");
        WriteManifest(ws, """{"id":"csm.wsmod","name":"WS"}""");
        tmp.Sub("game", "Mods");
        File.WriteAllText(System.IO.Path.Combine(game, "Mods", "disabled.txt"), "1234567890\n");
        var result = ScanIsolated(game);
        var workshop = Assert.Single(result.Mods, m => m.Source == ModSource.Workshop);
        Assert.False(workshop.Enabled);
    }

    [Fact]
    public void ParseLibraryFolders_ReadsVdfPaths_UnescapesBackslashes()
    {
        using var tmp = new TempDir();
        string vdf = System.IO.Path.Combine(tmp.Path, "libraryfolders.vdf");
        File.WriteAllText(vdf, "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\n\t}\n}\n");
        var paths = ModScanner.ParseLibraryFolders(vdf);
        Assert.Equal(2, paths.Count);
        Assert.Contains(@"C:\Program Files (x86)\Steam", paths);
        Assert.Contains(@"D:\SteamLibrary", paths);
    }


    [Fact]
    public void Scan_WorkshopOverride_IsAuthoritative()
    {
        using var tmp = new TempDir();
        string game = tmp.Sub("game");
        string overrideRoot = tmp.Sub("override", "2828020", "999");
        WriteManifest(overrideRoot, """{"id":"csm.override","name":"Override"}""");
        string otherRoot = tmp.Sub("other", "2828020", "111");
        WriteManifest(otherRoot, """{"id":"csm.other","name":"Other"}""");
        var result = ScanIsolated(game, tmp.Sub("override", "2828020"));
        Assert.Single(result.WorkshopDirs);
        Assert.Single(result.Mods);
        Assert.Equal("csm.override", Assert.Single(result.Mods).Id);
    }
}
