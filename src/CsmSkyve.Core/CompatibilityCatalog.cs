using System.Text.RegularExpressions;

namespace CsmSkyve.Core;

public enum FindingSeverity { Info, Warning, Critical }

public sealed class CompatibilityFinding
{
    public string Rule { get; set; } = string.Empty;
    public FindingSeverity Severity { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public List<string> Mods { get; set; } = [];
    public string Recommendation { get; set; } = string.Empty;
}

public static class CompatibilityCatalog
{
    private static readonly string[] HeavyTraffic =
    [
        "smart traffic", "traffic tools", "csm parking fix", "csm traffic unstuck",
        "csm u-turn killer", "csm realistic traffic"
    ];
    private static readonly string[] FiscalPolicy =
    [
        "simple economics", "economy tuning", "csm fair budget", "csm smart growth",
        "civic charter", "transitional government"
    ];
    private static readonly string[] Legacy = ["csm.realeconomy", "csm.signalcontrol", "csm.statecraft", "csm.civicpulse", "csm.dynamicworld"];
    private static readonly string[] Fused = ["csm.logisticsmobility", "csm.statecraftpulse"];
    private static readonly string[] VisualWeather = ["weather effects", "vibrancy", "meridian", "csm frame gen", "xess mfg"];

    // Word-boundary hotkey patterns; bare hex mod ids like "...f7f8f9..." must never match.
    private static readonly Regex F7Re = new(@"\bF7\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex F8Re = new(@"\bF8\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex F9F10Re = new(@"\b(F9|F10)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CtrlShiftRe = new(@"\bctrl\+shift\+[1-6]\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool Matches(string mod, string needle)
    {
        string a = Normalize(mod), b = Normalize(needle);
        return a.Contains(b, StringComparison.OrdinalIgnoreCase);
    }
    private static string Normalize(string s) => s.Replace("_", " ").Replace('-', ' ').Trim();

    /// <summary>
    /// Hotkey evidence must come from human-readable names only, or from dotted
    /// manifest ids (civis.metropolis); a bare GUID is opaque and must never
    /// produce a substring collision like "f7" inside a hex string.
    /// </summary>
    private static string HotkeyEvidence(ModEntry m)
    {
        string name = Normalize(m.Name);
        string id = m.Id.Contains('.') ? Normalize(m.Id) : string.Empty;
        return name + " " + id;
    }

    public static List<CompatibilityFinding> Analyze(IEnumerable<ModEntry> mods)
    {
        var findings = new List<CompatibilityFinding>();
        var enabled = mods.Where(m => m.Enabled).ToList();
        string Key(ModEntry m) => $"{m.DisplayName} [{m.Id}]";

        var traffic = enabled.Where(m => HeavyTraffic.Any(h => Matches(Key(m), h))).ToList();
        if (traffic.Count > 2)
            findings.Add(new CompatibilityFinding
            {
                Rule = "OverlappingTrafficStack", Severity = FindingSeverity.Warning,
                Title = $"{traffic.Count} heavy traffic modifiers enabled (threshold: 2)",
                Detail = "Multiple traffic overrides stack Harmony patches and can cause frame-time spikes and pathfinding churn (Dec 16 Perf RCA).",
                Mods = traffic.Select(Key).ToList(),
                Recommendation = "Keep at most two traffic modifiers; disable redundant ones with 'playset apply' or Mods/disabled.txt."
            });

        var fiscal = enabled.Where(m => FiscalPolicy.Any(h => Matches(Key(m), h))).ToList();
        if (fiscal.Count > 1)
            findings.Add(new CompatibilityFinding
            {
                Rule = "OverlappingFiscalPolicyStack", Severity = FindingSeverity.Warning,
                Title = $"{fiscal.Count} economy/policy modifiers overlap",
                Detail = "Redundant economy and policy modifiers patch the same budget and growth systems.",
                Mods = fiscal.Select(Key).ToList(),
                Recommendation = "Choose one fiscal stack; disable the others to avoid conflicting budget logic."
            });

        var fusedOn = enabled.Where(m => Fused.Any(h => Matches(Key(m), h))).ToList();
        var legacyOn = enabled.Where(m => Legacy.Any(h => Matches(Key(m), h))).ToList();
        if (fusedOn.Count > 0 && legacyOn.Count > 0)
            findings.Add(new CompatibilityFinding
            {
                Rule = "SupersededMod", Severity = FindingSeverity.Critical,
                Title = "Legacy mods enabled alongside fused replacements",
                Detail = "Legacy csm.realeconomy / signalcontrol / statecraft / civicpulse / dynamicworld are superseded by csm.logisticsmobility and csm.statecraftpulse.",
                Mods = legacyOn.Concat(fusedOn).Select(Key).ToList(),
                Recommendation = "Disable legacy mods; keep only the fused replacements."
            });

        // Hotkey collisions: word-boundary matches against human names (and dotted
        // ids only); hex GUIDs are opaque and cannot create hotkey evidence.
        var knownBindings = new (string Label, Regex Pattern)[]
        {
            ("F7", F7Re),
            ("F8", F8Re),
            ("F9/F10", F9F10Re),
            ("Ctrl+Shift+1..6", CtrlShiftRe)
        };
        foreach (var (label, pattern) in knownBindings)
        {
            var collisions = enabled.Where(m => pattern.IsMatch(HotkeyEvidence(m))).ToList();
            if (collisions.Count > 1)
                findings.Add(new CompatibilityFinding
                {
                    Rule = "HotkeyCollision", Severity = FindingSeverity.Warning,
                    Title = $"Hotkey collision on {label}",
                    Detail = $"{collisions.Count} enabled mods claim {label} bindings.",
                    Mods = collisions.Select(Key).ToList(),
                    Recommendation = $"Rebind or disable one of the mods using {label}."
                });
        }

        // Known code-mod advisory: PlotPlus.dll patches Raycaster.HoverLot_Patch2.
        var plotPlus = enabled.Where(m => m.DllFiles.Any(d =>
            d.EndsWith("PlotPlus.dll", StringComparison.OrdinalIgnoreCase)) ||
            Matches(m.Name, "Plots Plus")).ToList();
        if (plotPlus.Count > 0)
            findings.Add(new CompatibilityFinding
            {
                Rule = "PlotPlusHoverLotPatch", Severity = FindingSeverity.Critical,
                Title = "PlotPlus.dll patches Raycaster.HoverLot_Patch2",
                Detail = "PlotPlus.dll Harmony-patches Raycaster.HoverLot_Patch2 and is a known NullReferenceException storm source (see Player.log diagnostics).",
                Mods = plotPlus.Select(Key).ToList(),
                Recommendation = "Disable Plots Plus or update it for the current game build; verify the HoverLot_Patch2 exception storm clears."
            });

        var visuals = enabled.Where(m => VisualWeather.Any(h => Matches(Key(m), h))).ToList();
        if (visuals.Count > 1)
            findings.Add(new CompatibilityFinding
            {
                Rule = "VisualWeatherOverlap", Severity = FindingSeverity.Warning,
                Title = $"{visuals.Count} visual/weather/frame-gen modifiers overlap",
                Detail = "Weather Effects, Vibrancy, Meridian, and CSM Frame Gen (XeSS MFG) can conflict and hide real render resolution.",
                Mods = visuals.Select(Key).ToList(),
                Recommendation = "Prefer native render resolution over XeSS MFG illusion; keep one visual stack enabled."
            });

        return findings;
    }
}
