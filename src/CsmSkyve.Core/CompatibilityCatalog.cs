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

    private static bool Matches(string mod, string needle)
    {
        string a = Normalize(mod), b = Normalize(needle);
        return a.Contains(b, StringComparison.OrdinalIgnoreCase);
    }
    private static string Normalize(string s) => s.Replace("_", " ").Replace('-', ' ').Trim();

    public static List<CompatibilityFinding> Analyze(IEnumerable<ModEntry> mods)
    {
        var findings = new List<CompatibilityFinding>();
        var enabled = mods.Where(m => m.Enabled).ToList();
        string Key(ModEntry m) => $"{m.Id} [{m.Name}]";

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

        // Hotkey collisions: known binding groups. Mods declaring these bindings in manifest or name collide.
        var knownBindings = new Dictionary<string, string[]>
        {
            ["F7"] = ["f7"],
            ["F8"] = ["f8"],
            ["F9/F10"] = ["f9", "f10", "civis.metropolis"],
            ["Ctrl+Shift+1..6"] = ["ctrl+shift+1", "ctrl+shift+2", "ctrl+shift+3", "ctrl+shift+4", "ctrl+shift+5", "ctrl+shift+6", "hotkey"]
        };
        foreach (var (label, needles) in knownBindings)
        {
            var collisions = enabled.Where(m => needles.Any(n => Matches(Key(m), n))).ToList();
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
