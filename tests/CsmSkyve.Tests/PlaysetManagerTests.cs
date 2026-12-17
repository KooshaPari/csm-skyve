using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class PlaysetManagerTests
{
    [Fact]
    public void SaveListDiff_WorksInTempDir()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        PlaysetManager.Save(data, "VanillaSafe", ["ws:1", "local:A"]);
        PlaysetManager.Save(data, "OptimalityDLC", ["ws:1", "local:B"]);
        Assert.Equal(2, PlaysetManager.List(data).Count);
        var diff = PlaysetManager.Diff(data, "VanillaSafe", "OptimalityDLC");
        Assert.Equal(["local:A"], diff.OnlyInLeft);
        Assert.Equal(["local:B"], diff.OnlyInRight);
    }

    [Fact]
    public void DryRun_DoesNotWrite()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        string game = tmp.Sub("game");
        PlaysetManager.Save(data, "P", ["ws:9"]);
        var result = PlaysetManager.Apply(data, "P", game, dryRun: true);
        Assert.True(result.DryRun);
        Assert.False(File.Exists(System.IO.Path.Combine(game, "Mods", "disabled.txt")));
    }

    [Fact]
    public void Apply_IsTransactional_WithBackup()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        string game = tmp.Sub("game");
        string mods = tmp.Sub("game", "Mods");
        string disabled = System.IO.Path.Combine(mods, "disabled.txt");
        File.WriteAllText(disabled, "ws:old\n# comment\n");
        PlaysetManager.Save(data, "P", ["ws:new", "local:X"]);
        var result = PlaysetManager.Apply(data, "P", game, dryRun: false);
        Assert.False(result.RolledBack);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath!));
        Assert.Equal("ws:old\n# comment\n", File.ReadAllText(result.BackupPath!));
        Assert.Equal(["local:X", "ws:new"], File.ReadAllLines(disabled).Where(l => l.Length > 0));
    }

    [Fact]
    public void Apply_WhenSaveFails_RollsBack()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        string game = tmp.Sub("game");
        string mods = tmp.Sub("game", "Mods");
        string disabled = System.IO.Path.Combine(mods, "disabled.txt");
        string original = "ws:keep\n";
        File.WriteAllText(disabled, original);
        var set = PlaysetManager.Save(data, "P", ["ws:x"]);
        // Corrupt playset to force an error path: remove file after saving.
        File.Delete(System.IO.Path.Combine(data, "P.json"));
        Assert.Throws<FileNotFoundException>(() => PlaysetManager.Apply(data, "P", game));
        Assert.Equal(original, File.ReadAllText(disabled));
    }


    [Fact]
    public void Save_IsAtomic_LeavesNoTmpFile()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("playsets");
        PlaysetManager.Save(data, "Atomic", ["ws:1", "local:A"]);
        string jsonPath = System.IO.Path.Combine(data, "Atomic.json");
        string tmpPath = jsonPath + ".tmp";
        Assert.True(File.Exists(jsonPath));
        Assert.False(File.Exists(tmpPath));
        var loaded = PlaysetManager.Load(data, "Atomic");
        Assert.NotNull(loaded);
        Assert.Equal(["local:A", "ws:1"], loaded!.DisabledEntries);
        // Re-save must overwrite cleanly, still no tmp residue.
        PlaysetManager.Save(data, "Atomic", ["ws:2"]);
        Assert.False(File.Exists(tmpPath));
        Assert.Equal(["ws:2"], PlaysetManager.Load(data, "Atomic")!.DisabledEntries);
    }
}
