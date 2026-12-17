using System.Text.Json;
using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class SaveClonerTests
{
    [Fact]
    public void Clone_CopiesRewritesCityNameAndKeepsSourceUnchanged()
    {
        using var tmp = new TempDir();
        string save = tmp.Sub("game", "Saves", "Src");
        File.WriteAllText(System.IO.Path.Combine(save, "saveInfo.csm"), """{"SaveInfo.cityName":"OldTown","other":1}""");
        File.WriteAllText(System.IO.Path.Combine(save, "data.bin"), "abc");
        string before = File.ReadAllText(System.IO.Path.Combine(save, "saveInfo.csm"));

        var result = SaveCloner.Clone(tmp.Sub("game"), "Src", "Dst", "NewTown");
        Assert.True(result.SourceUnchanged);
        Assert.Equal(before, File.ReadAllText(System.IO.Path.Combine(save, "saveInfo.csm")));
        Assert.Equal(2, result.Files.Count);
        using var doc = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(result.Destination, "saveInfo.csm")));
        Assert.Equal("NewTown", doc.RootElement.GetProperty("SaveInfo.cityName").GetString());
    }

    [Fact]
    public void Clone_RefusesInvalidNamesAndExistingDestination()
    {
        using var tmp = new TempDir();
        string game = tmp.Sub("game");
        tmp.Sub("game", "Saves", "Src");
        Assert.Throws<ArgumentException>(() => SaveCloner.Clone(game, "..", "Dst", "Town"));
        Assert.Throws<DirectoryNotFoundException>(() => SaveCloner.Clone(game, "Missing", "Dst", "Town"));
    }


    [Fact]
    public void Clone_BinaryMemoryPackSaveInfo_FailsClosedAndNeverCorruptsBinary()
    {
        using var tmp = new TempDir();
        string save = tmp.Sub("game", "Saves", "Src");
        // Realistic MemoryPack-style binary blob: invalid UTF-8, does not start with '{'.
        byte[] binary = [0x0D, 0x00, 0x00, 0x00, 0x4F, 0x6C, 0x64, 0x54, 0xFF, 0xFE, 0x01, 0x00, 0x03];
        File.WriteAllBytes(System.IO.Path.Combine(save, "saveInfo.csm"), binary);
        string game = tmp.Sub("game");

        var ex = Assert.Throws<BinarySaveInfoException>(() => SaveCloner.Clone(game, "Src", "Dst", "NewTown"));
        Assert.Contains("MemoryPack", ex.Message);
        // Source remains byte-for-byte identical.
        Assert.Equal(binary, File.ReadAllBytes(System.IO.Path.Combine(save, "saveInfo.csm")));
        // No half-cloned destination is left behind.
        Assert.False(Directory.Exists(System.IO.Path.Combine(game, "Saves", "Dst")));
        Assert.True(SaveCloner.IsBinarySaveInfo(binary));
        Assert.False(SaveCloner.IsBinarySaveInfo(System.Text.Encoding.UTF8.GetBytes("{\"cityName\":\"X\"}")));
    }
}
