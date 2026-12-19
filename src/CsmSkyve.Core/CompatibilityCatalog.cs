using System.Text.RegularExpressions;

namespace CsmSkyve.Core;

public enum FindingSeverity { Info, Warning, Critical }

/// <summary>A single mod that should be disabled to resolve a finding.</summary>
public sealed class RemediationTarget
{
    /// <summary>Exact key written to Mods/disabled.txt (ws:&lt;id&gt; or local:&lt;folder&gt;).</summary>
    public string DisabledKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>One-click remediation plan for a finding.</summary>
public sealed class RemediationPlan
{
    public string Rule { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public FindingSeverity Severity { get; set; }
    /// <summary>Exact mod IDs / disabled.txt keys to disable.</summary>
    public List<string> ModIds { get; set; } = [];
    public List<RemediationTarget> Targets { get; set; } = [];
    /// <summary>Human-readable one-click target list.</summary>
    public string TargetList => string.Join(", ", Targets.Select(t => t.DisplayName));
    public string KeyList => string.Join(", ", ModIds);
}

public sealed class CompatibilityFinding
{
    public string Rule { get; set; } = string.Empty;
    public FindingSeverity Severity { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public List<string> Mods { get; set; } = [];
    public string Recommendation { get; set; } = string.Empty;
    /// <summary>Category shown on the Compatibility view cards.</summary>
    public string Category { get; set; } = string.Empty;
    public RemediationPlan? Remediation { get; set; }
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

    /// <summary>Exact disabled.txt key for a mod.</summary>
    public static string DisabledKey(ModEntry m) => m.Source == ModSource.Workshop && !string.IsNullOrWhiteSpace(m.WorkshopId)
        ? "ws:" + m.WorkshopId
        : "local:" + m.Folder;

    /// <summary>Human-readable ID label for a mod.</summary>
    public static string ModIdLabel(ModEntry m) => string.IsNullOrWhiteSpace(m.Id) ? DisabledKey(m) : m.Id;

    private static RemediationPlan Plan(string rule, string title, FindingSeverity severity, IEnumerable<ModEntry> targets, string reason)
    {
        var list = targets.Select(m => new RemediationTarget
        {
            DisabledKey = DisabledKey(m), DisplayName = m.DisplayName, Reason = reason
        }).ToList();
        return new RemediationPlan
        {
            Rule = rule, Title = title, Severity = severity,
            ModIds = list.Select(t => t.DisabledKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Targets = list
        };
    }

    /// <summary>Conflict severity for a single mod derived from the live catalog findings.</summary>
    public static ConflictSeverity SeverityFor(ModEntry mod)
    {
        if (!mod.Enabled) return ConflictSeverity.None;
        var findings = Analyze([mod]);
        return findings.Count == 0 ? ConflictSeverity.None
            : findings.Any(f => f.Severity == FindingSeverity.Critical) ? ConflictSeverity.Critical
            : findings.Any(f => f.Severity == FindingSeverity.Warning) ? ConflictSeverity.Warning
            : ConflictSeverity.Info;
    }

    /// <summary>
    /// Recommended Disable Set: union of all one-click remediation targets across
    /// every finding, mapped to exact disabled.txt keys for 1-click staging.
    /// </summary>
    public static IReadOnlyList<RemediationTarget> RecommendedDisableSet(IEnumerable<ModEntry> mods)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RemediationTarget>();
        foreach (var finding in Analyze(mods))
        {
            if (finding.Remediation is null) continue;
            foreach (var target in finding.Remediation.Targets)
            {
                if (seen.Add(target.DisabledKey)) result.Add(target);
            }
        }
        return result;
    }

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
        {
            // Keep the first two, disable the redundant remainder.
            var redundant = traffic.Skip(2).ToList();
            findings.Add(new CompatibilityFinding
            {
                Rule = "OverlappingTrafficStack", Severity = FindingSeverity.Warning,
                Category = "Overlapping Traffic Stack",
                Title = $"{traffic.Count} heavy traffic modifiers enabled (threshold: 2)",
                Detail = "Multiple traffic overrides stack Harmony patches and can cause frame-time spikes and pathfinding churn (Dec 16 Perf RCA).",
                Mods = traffic.Select(Key).ToList(),
                Recommendation = "Keep at most two traffic modifiers; disable redundant ones with 'playset apply' or Mods/disabled.txt.",
                Remediation = Plan("OverlappingTrafficStack", "Overlapping Traffic Stack", FindingSeverity.Warning,
                    redundant, "Redundant traffic modifier beyond the two-mod threshold")
            });
        }

        var fiscal = enabled.Where(m => FiscalPolicy.Any(h => Matches(Key(m), h))).ToList();
        if (fiscal.Count > 1)
        {
            findings.Add(new CompatibilityFinding
            {
                Rule = "OverlappingFiscalPolicyStack", Severity = FindingSeverity.Warning,
                Category = "Overlapping Fiscal Stack",
                Title = $"{fiscal.Count} economy/policy modifiers overlap",
                Detail = "Redundant economy and policy modifiers patch the same budget and growth systems.",
                Mods = fiscal.Select(Key).ToList(),
                Recommendation = "Choose one fiscal stack; disable the others to avoid conflicting budget logic.",
                Remediation = Plan("OverlappingFiscalPolicyStack", "Overlapping Fiscal Stack", FindingSeverity.Warning,
                    fiscal.Skip(1), "Redundant fiscal/policy modifier; keep the first")
            });
        }

        var fusedOn = enabled.Where(m => Fused.Any(h => Matches(Key(m), h))).ToList();
        var legacyOn = enabled.Where(m => Legacy.Any(h => Matches(Key(m), h))).ToList();
        if (fusedOn.Count > 0 && legacyOn.Count > 0)
        {
            findings.Add(new CompatibilityFinding
            {
                Rule = "SupersededMod", Severity = FindingSeverity.Critical,
                Category = "Superseded Legacy Mods",
                Title = "Legacy mods enabled alongside fused replacements",
                Detail = "Legacy csm.realeconomy / signalcontrol / statecraft / civicpulse / dynamicworld are superseded by csm.logisticsmobility and csm.statecraftpulse.",
                Mods = legacyOn.Concat(fusedOn).Select(Key).ToList(),
                Recommendation = "Disable legacy mods; keep only the fused replacements.",
                Remediation = Plan("SupersededMod", "Superseded Legacy Mods", FindingSeverity.Critical,
                    legacyOn, "Legacy mod superseded by a fused replacement")
            });
        }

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
            {
                findings.Add(new CompatibilityFinding
                {
                    Rule = "HotkeyCollision", Severity = FindingSeverity.Warning,
                    Category = "Hotkey Collisions",
                    Title = $"Hotkey collision on {label}",
                    Detail = $"{collisions.Count} enabled mods claim {label} bindings.",
                    Mods = collisions.Select(Key).ToList(),
                    Recommendation = $"Rebind or disable one of the mods using {label}.",
                    Remediation = Plan("HotkeyCollision", "Hotkey Collisions", FindingSeverity.Warning,
                        collisions.Skip(1), $"Duplicate {label} binding; keep the first")
                });
            }
        }

        // Known code-mod advisory: PlotPlus.dll patches Raycaster.HoverLot_Patch2.
        var plotPlus = enabled.Where(m => m.DllFiles.Any(d =>
            d.EndsWith("PlotPlus.dll", StringComparison.OrdinalIgnoreCase)) ||
            Matches(m.Name, "Plots Plus")).ToList();
        if (plotPlus.Count > 0)
        {
            findings.Add(new CompatibilityFinding
            {
                Rule = "PlotPlusHoverLotPatch", Severity = FindingSeverity.Critical,
                Category = "PlotPlus Raycast NRE Culprit",
                Title = "PlotPlus.dll patches Raycaster.HoverLot_Patch2",
                Detail = "PlotPlus.dll Harmony-patches Raycaster.HoverLot_Patch2 and is a known NullReferenceException storm source (see Player.log diagnostics).",
                Mods = plotPlus.Select(Key).ToList(),
                Recommendation = "Disable Plots Plus or update it for the current game build; verify the HoverLot_Patch2 exception storm clears.",
                Remediation = Plan("PlotPlusHoverLotPatch", "PlotPlus Raycast NRE Culprit", FindingSeverity.Critical,
                    plotPlus, "Known Raycaster.HoverLot_Patch2 NullReferenceException storm source")
            });
        }

        var visuals = enabled.Where(m => VisualWeather.Any(h => Matches(Key(m), h))).ToList();
        if (visuals.Count > 1)
        {
            findings.Add(new CompatibilityFinding
            {
                Rule = "VisualWeatherOverlap", Severity = FindingSeverity.Warning,
                Category = "Visual/FrameGen Overlap",
                Title = $"{visuals.Count} visual/weather/frame-gen modifiers overlap",
                Detail = "Weather Effects, Vibrancy, Meridian, and CSM Frame Gen (XeSS MFG) can conflict and hide real render resolution.",
                Mods = visuals.Select(Key).ToList(),
                Recommendation = "Prefer native render resolution over XeSS MFG illusion; keep one visual stack enabled.",
                Remediation = Plan("VisualWeatherOverlap", "Visual/FrameGen Overlap", FindingSeverity.Warning,
                    visuals.Skip(1), "Redundant visual/weather/frame-gen modifier")
            });
        }

        return findings;
    }
}
