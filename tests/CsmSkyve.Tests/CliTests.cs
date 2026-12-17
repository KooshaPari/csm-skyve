using System.Text.Json;
using CsmSkyve.Cli;
using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class CliTests
{
    [Fact]
    public void Scan_JsonIsParseable()
    {
        using var tmp = new TempDir();
        string local = tmp.Sub("Mods", "CliMod");
        File.WriteAllText(System.IO.Path.Combine(local, "mod.json"), """{"id":"cli.mod","name":"CLI Mod"}""");
        var sw = new StringWriter();
        string emptyWs = tmp.Sub("empty-workshop");
        int code = CliProgram.Run(["scan", "--game-dir", tmp.Path, "--workshop-dir", emptyWs, "--json"], sw);
        Assert.Equal(0, code);
        using var doc = JsonDocument.Parse(sw.ToString());
        Assert.True(doc.RootElement.GetProperty("scan").GetProperty("mods").GetArrayLength() >= 1);
        Assert.True(doc.RootElement.TryGetProperty("findings", out _));
    }

    [Fact]
    public void LogAudit_HumanAndJsonWork()
    {
        using var tmp = new TempDir();
        string log = System.IO.Path.Combine(tmp.Path, "Player.log");
        File.WriteAllText(log, "01:00:00 Starting load\n01:00:02 Game version: 3.0\n01:00:10 Done\n");
        var sw = new StringWriter();
        Assert.Equal(0, CliProgram.Run(["log-audit", "--log", log], sw));
        Assert.Contains("Game: 3.0", sw.ToString());
        var sw2 = new StringWriter();
        Assert.Equal(0, CliProgram.Run(["log-audit", "--log", log, "--json"], sw2));
        using var doc = JsonDocument.Parse(sw2.ToString());
        Assert.Equal("3.0", doc.RootElement.GetProperty("gameVersion").GetString());
    }

    [Fact]
    public void Playset_FullCliLifecycle()
    {
        using var tmp = new TempDir();
        string data = tmp.Sub("data");
        string game = tmp.Sub("game");
        string mods = tmp.Sub("game", "Mods");
        File.WriteAllText(System.IO.Path.Combine(mods, "disabled.txt"), "ws:1\n");
        Assert.Equal(0, CliProgram.Run(["playset", "save", "VanillaSafe", "--data-dir", data, "--game-dir", game], new StringWriter()));
        var list = new StringWriter();
        Assert.Equal(0, CliProgram.Run(["playset", "list", "--data-dir", data], list));
        Assert.Contains("VanillaSafe", list.ToString());
        var dry = new StringWriter();
        Assert.Equal(0, CliProgram.Run(["playset", "apply", "VanillaSafe", "--dry-run", "--data-dir", data, "--game-dir", game], dry));
        Assert.Contains("DRY RUN", dry.ToString());
        Assert.Equal("ws:1\n", File.ReadAllText(System.IO.Path.Combine(mods, "disabled.txt")));
        Assert.Equal(0, CliProgram.Run(["playset", "apply", "VanillaSafe", "--data-dir", data, "--game-dir", game], new StringWriter()));
        Assert.True(Directory.GetFiles(mods, "disabled.txt.*.bak").Length >= 1);
    }

    [Fact]
    public void Launch_DryRunNeverStartsProcess()
    {
        var sw = new StringWriter();
        Assert.Equal(0, CliProgram.Run(["launch", "--mode", "no-code-mods", "--dry-run"], sw));
        Assert.Contains("DRY RUN", sw.ToString());
        Assert.Contains("steam://rungameid/2828020", sw.ToString());
    }
}
