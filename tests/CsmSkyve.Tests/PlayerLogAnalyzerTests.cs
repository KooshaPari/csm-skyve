using CsmSkyve.Core;
using Xunit;

namespace CsmSkyve.Tests;

public class PlayerLogAnalyzerTests
{
    [Fact]
    public void DetectsNreStormFrameGenAndLoadStages()
    {
        string log = """
            01:00:00 Game version: 1.9.4
            01:00:01 GPU: NVIDIA RTX 4070, VRAM: 12 GB
            01:00:02 Starting load
            Active mods: 23
            Content count: 117
            Loaded objects: 84521
            [CSMFrameGen] Rendered FPS: 120 Displayed FPS: 60 RenderRes: 1280x720 DisplayRes: 1920x1080
            Harmony patch applied for ModA
            Harmony patch applied for ModB
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            NullReferenceException: Object reference not set at Raycaster.HoverLot_Patch2
              at Raycaster.HoverLot_Patch2 (...)
            01:00:45 Done loading
            """;
        var a = PlayerLogAnalyzer.Analyze(log, "fixture.log");
        Assert.Equal("1.9.4", a.GameVersion);
        Assert.Contains("RTX 4070", a.Gpu);
        Assert.Equal("12 GB", a.Vram);
        Assert.Equal(23, a.ActiveMods);
        Assert.Equal(117, a.ActiveContent);
        Assert.Equal(84521, a.LoadedObjects);
        Assert.Equal(43, a.StartupSeconds, 0.01);
        Assert.Equal(120, a.RenderedFps);
        Assert.Equal(60, a.DisplayedFps);
        Assert.Equal("1280x720", a.RenderRes.Replace(" ", ""));
        Assert.Equal("1920x1080", a.DisplayRes.Replace(" ", ""));
        Assert.Contains(a.Findings, f => f.Category == "Exception" && f.Title.Contains("Raycaster.HoverLot_Patch2") && f.Count == 10 && f.Severity == FindingSeverity.Critical);
        Assert.Contains(a.Findings, f => f.Category == "FrameGen" && f.Title.Contains("synthetic", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DetectsMaxFieldsAndMissingMethod()
    {
        string log = """
            MissingMethodException: Method not found: City.Load
              at MyMod.Patch (...)
            KeyedBlockException: MaxFieldsPerBlock exceeded for KeyedBlock
              at KeyedBlock.Write (...)
            KeyedBlockException: MaxFieldsPerBlock exceeded for KeyedBlock
              at KeyedBlock.Write (...)
            """;
        var a = PlayerLogAnalyzer.Analyze(log);
        Assert.Contains(a.Findings, f => f.Title.Contains("MissingMethodException"));
        Assert.Contains(a.Findings, f => f.Title.Contains("MaxFieldsPerBlock"));
    }

    [Fact]
    public void MissingFileReportsInfoFinding()
    {
        var a = PlayerLogAnalyzer.AnalyzeFile("/nonexistent/Player.log");
        Assert.Contains(a.Findings, f => f.Category == "Input" && f.Severity == FindingSeverity.Info);
    }

    [Fact]
    public void JsonRoundtripWorks()
    {
        var a = PlayerLogAnalyzer.Analyze("Game version: 2.0\n");
        string json = PlayerLogAnalyzer.ToJson(a);
        Assert.Contains("\"gameVersion\"", json);
        Assert.Equal("2.0", a.GameVersion);
    }


    [Fact]
    public void DetectsRealCsmLogLines_ModContentGpuHarmony()
    {
        string log = """
            Initialize engine version: 2022.3.62f3 (96770f904ca7)
            Direct3D:
                Version:         Direct3D 12 [level 12.1]
                Renderer:        NVIDIA GeForce RTX 3090 Ti (ID=0x2203)
                Vendor:          NVIDIA
            [MOD] 104 mods active, 160 content items loaded
            [Code Mod: CSM: Statecraft, Central Bank & Civic Pulse (DLC 2)] DLC 2 loaded. Harmony patches: 10/10 active (Priority.Low additive postfixes).
            [Code Mod: CSM: Logistics & Mobility (DLC 1)] Harmony patches: 5/5 active (Priority.Low additive postfixes)
            [Code Mod: Civis Metropolis] [CivisMetropolis] TerritoryBuildGateShim: HEALTHY (8/8 targets active)
            [Code Mod: Civis Metropolis] [CivisMetropolis] NativeToolbarAndParcelShim: HEALTHY (4/4 patches)
            """;
        var a = PlayerLogAnalyzer.Analyze(log, "real-csm.log");
        Assert.Equal(104, a.ActiveMods);
        Assert.Equal(160, a.ActiveContent);
        Assert.Contains("NVIDIA GeForce RTX 3090 Ti", a.Gpu);
        Assert.DoesNotContain("ID=", a.Gpu);
        Assert.Equal("2022.3.62f3", a.GameVersion);
        Assert.Equal(10, a.HarmonyPatchCount);
    }

    [Fact]
    public void DetectsBareHarmonyPatchCounts_WithoutWordHarmony()
    {
        string log = """
            [Code Mod: Civis Metropolis] TerritoryBuildGateShim: HEALTHY (8/8 targets active)
            [Code Mod: Civis Metropolis] NativeToolbarAndParcelShim: HEALTHY (4/4 patches)
            """;
        var a = PlayerLogAnalyzer.Analyze(log);
        Assert.Equal(8, a.HarmonyPatchCount);
    }
}
