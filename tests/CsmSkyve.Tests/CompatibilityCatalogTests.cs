using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class CompatibilityCatalogTests
{
    private static ModEntry M(string id, string name, bool enabled = true) => new() { Id = id, Name = name, Enabled = enabled };

    [Fact]
    public void TrafficStack_WarnsWhenMoreThanTwoHeavyModifiers()
    {
        var mods = new[]
        {
            M("1", "Smart Traffic"), M("2", "Traffic Tools"), M("3", "CSM Parking Fix"), M("4", "CSM U-Turn Killer")
        };
        var findings = CompatibilityCatalog.Analyze(mods);
        Assert.Contains(findings, f => f.Rule == "OverlappingTrafficStack" && f.Severity == FindingSeverity.Warning && f.Mods.Count == 4);
    }

    [Fact]
    public void TrafficStack_NoWarningAtTwo()
    {
        var findings = CompatibilityCatalog.Analyze([M("1", "Smart Traffic"), M("2", "Traffic Tools")]);
        Assert.DoesNotContain(findings, f => f.Rule == "OverlappingTrafficStack");
    }

    [Fact]
    public void FiscalStack_WarnsOnOverlap()
    {
        var findings = CompatibilityCatalog.Analyze([M("1", "Simple Economics"), M("2", "Civic Charter")]);
        Assert.Contains(findings, f => f.Rule == "OverlappingFiscalPolicyStack");
    }

    [Fact]
    public void Superseded_FlagsLegacyAlongsideFused()
    {
        var findings = CompatibilityCatalog.Analyze([M("a", "csm.realeconomy"), M("b", "csm.logisticsmobility")]);
        Assert.Contains(findings, f => f.Rule == "SupersededMod" && f.Severity == FindingSeverity.Critical);
    }

    [Fact]
    public void Superseded_IgnoresDisabledLegacy()
    {
        var findings = CompatibilityCatalog.Analyze([M("a", "csm.realeconomy", enabled: false), M("b", "csm.logisticsmobility")]);
        Assert.DoesNotContain(findings, f => f.Rule == "SupersededMod");
    }

    [Fact]
    public void Hotkey_DetectsCollision()
    {
        var findings = CompatibilityCatalog.Analyze([M("a", "Mod F7 binder"), M("b", "Another F7 binder")]);
        Assert.Contains(findings, f => f.Rule == "HotkeyCollision" && f.Title.Contains("F7"));
    }

    [Fact]
    public void VisualWeather_DetectsOverlap()
    {
        var findings = CompatibilityCatalog.Analyze([M("a", "Weather Effects"), M("b", "CSM Frame Gen")]);
        Assert.Contains(findings, f => f.Rule == "VisualWeatherOverlap");
    }
}
