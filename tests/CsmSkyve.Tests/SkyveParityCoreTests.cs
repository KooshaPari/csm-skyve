using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class SkyveParityCoreTests
{
    private static void WriteManifest(string dir, string json) => File.WriteAllText(Path.Combine(dir, "mod.json"), json);

    [Fact]
    public void ModEntry_ParsesDescription_AndDetectsCodeDllFromFolderScan()
    {
        using var tmp = new TempDir();
        string ws = tmp.Sub("workshop", "content", "2828020", "111");
        WriteManifest(ws, """{"id":"csm.detail","title":"Detail Mod","description":"A useful description","author":"Ada","version":"3.0"}""");
        File.WriteAllBytes(Path.Combine(ws, "Patched.dll"), [0x4D, 0x5A]);
        File.WriteAllBytes(Path.Combine(ws, "asset.csmpkg"), [0x01]);

        var mod = Assert.Single(ModScanner.Scan(tmp.Path, null, discoverSteam: false).Mods);
        Assert.Equal("A useful description", mod.Description);
        Assert.True(mod.HasCodeDll);
        Assert.Contains("Patched.dll", mod.DllFiles);
        Assert.True(mod.HasAssets);
        Assert.Contains("asset.csmpkg", mod.CsmpkgFiles);
    }

    [Fact]
    public void ModEntry_HasAssetsFromSourceField()
    {
        var mod = new ModEntry { AssetSource = "Assets/Fonts", CsmpkgFiles = [] };
        Assert.True(mod.HasAssets);
        Assert.False(mod.HasCodeDll);
    }

    [Fact]
    public void Catalog_RecommendedDisableSet_UsesExactConflictIds()
    {
        var mods = new[]
        {
            new ModEntry { Id = "legacy1", Folder = "LegacyEconomy", Name = "csm.realeconomy", Enabled = true },
            new ModEntry { Id = "fused", Folder = "Fused", Name = "csm.logisticsmobility", Enabled = true },
            new ModEntry { Id = "plot", Folder = "PlotPlus", Name = "Plots Plus", WorkshopId = "12345", Source = ModSource.Workshop, Enabled = true,
                DllFiles = ["PlotPlus.dll"] }
        };

        var findings = CompatibilityCatalog.Analyze(mods);
        var superseded = Assert.Single(findings, f => f.Rule == "SupersededMod");
        Assert.NotNull(superseded.Remediation);
        Assert.Contains("local:LegacyEconomy", superseded.Remediation!.ModIds);
        Assert.DoesNotContain("local:Fused", superseded.Remediation.ModIds);

        var plot = Assert.Single(findings, f => f.Rule == "PlotPlusHoverLotPatch");
        Assert.NotNull(plot.Remediation);
        Assert.Equal(["ws:12345"], plot.Remediation!.ModIds);

        var recommended = CompatibilityCatalog.RecommendedDisableSet(mods);
        Assert.Contains(recommended, t => t.DisabledKey == "local:LegacyEconomy");
        Assert.Contains(recommended, t => t.DisabledKey == "ws:12345");
        Assert.Equal(ConflictSeverity.Critical, mods[2].ConflictSeverity);
    }

    [Fact]
    public void PlaysetManager_RenameDeleteClone_WorkInTempDir()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        PlaysetManager.Save(data, "Old", ["ws:1"]);
        var renamed = PlaysetManager.Rename(data, "Old", "New");
        Assert.Equal("New", renamed.Name);
        Assert.Contains("New", PlaysetManager.List(data));
        Assert.DoesNotContain("Old", PlaysetManager.List(data));

        var clone = PlaysetManager.Clone(data, "New", "Copy");
        Assert.Equal(["ws:1"], clone.DisabledEntries);
        Assert.True(PlaysetManager.Delete(data, "Copy"));
        Assert.False(PlaysetManager.Delete(data, "Copy"));
        Assert.DoesNotContain("Copy", PlaysetManager.List(data));
    }

    [Fact]
    public void PlaysetManager_ExportImportJson_RoundTrips()
    {
        using var tmp = new TempDir();
        string a = tmp.Sub("a"), b = tmp.Sub("b");
        PlaysetManager.Save(a, "Travel", ["ws:1", "local:A"], "travel set");
        string json = PlaysetManager.ExportPlaysetJson(a, "Travel");
        Assert.Contains("\"disabledEntries\"", json);
        var imported = PlaysetManager.ImportPlaysetJson(b, json);
        Assert.Equal("Travel", imported.Name);
        Assert.Equal(["local:A", "ws:1"], imported.DisabledEntries);
        Assert.Equal("travel set", imported.Description);
        Assert.Throws<IOException>(() => PlaysetManager.ImportPlaysetJson(b, json));
    }

    [Fact]
    public void EnsureBuiltInPresets_CreatesThree_WithoutDisabledTxt()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        string game = tmp.Sub("game");
        var mods = new[]
        {
            new ModEntry { Id = "keep", Folder = "Keep", Name = "Civis Metropolis", Enabled = true, Source = ModSource.Local },
            new ModEntry { Id = "plot", Folder = "Plot", Name = "Plots Plus", WorkshopId = "99", Enabled = true, Source = ModSource.Workshop, DllFiles = ["PlotPlus.dll"] }
        };
        var created = PlaysetManager.EnsureBuiltInPresets(data, mods);
        Assert.Equal(3, created.Count);
        Assert.All(created, n => Assert.Contains(n, PlaysetManager.List(data)));
        Assert.Contains("ws:99", PlaysetManager.Load(data, PlaysetManager.PerfCleanNoPlotPlus)!.DisabledEntries);
        Assert.False(File.Exists(Path.Combine(game, "Mods", "disabled.txt")));
        // Idempotent.
        Assert.Empty(PlaysetManager.EnsureBuiltInPresets(data, mods));
    }

    [Fact]
    public void DiffAgainstCurrent_ReadsWithoutWriting()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        PlaysetManager.Save(data, "P", ["ws:1", "local:A"]);
        var diff = PlaysetManager.DiffAgainstCurrent(data, "P", ["ws:1", "local:B"]);
        Assert.Equal(["local:A"], diff.OnlyInLeft);
        Assert.Equal(["local:B"], diff.OnlyInRight);
    }
}
