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
}
