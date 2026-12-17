using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CsmSkyve.Core;

public sealed class DiagnosticFinding
{
    public FindingSeverity Severity { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public string Recommendation { get; set; } = string.Empty;
    public int Count { get; set; } = 1;
}

public sealed class LogAnalysis
{
    public string LogPath { get; set; } = string.Empty;
    public string GameVersion { get; set; } = "unknown";
    public string Gpu { get; set; } = "unknown";
    public string Vram { get; set; } = "unknown";
    public double StartupSeconds { get; set; }
    public int ActiveMods { get; set; }
    public int ActiveContent { get; set; }
    public int LoadedObjects { get; set; }
    public int RenderedFps { get; set; }
    public int DisplayedFps { get; set; }
    public string RenderRes { get; set; } = "unknown";
    public string DisplayRes { get; set; } = "unknown";
    public int HarmonyPatchCount { get; set; }
    public List<DiagnosticFinding> Findings { get; set; } = [];
}

public static class PlayerLogAnalyzer
{
    private static readonly Regex VersionRe = new(@"(?i)(game\s*version|version)\s*[:=]\s*(?<v>[0-9][0-9a-z\.\-_]*)", RegexOptions.Compiled);
    private static readonly Regex UnityVersionRe = new(@"(?i)initialize\s+engine\s+version:\s*(?<v>[0-9][0-9a-z\.\-_]*)", RegexOptions.Compiled);
    // Real CSM: "    Renderer:        NVIDIA GeForce RTX 3090 Ti (ID=0x2203)"
    private static readonly Regex RendererRe = new(@"(?i)^\s*Renderer:\s*(?<gpu>[^\r\n]+)", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex GpuRe = new(@"(?i)(gpu|graphics\s*device|adapter)\s*[:=]\s*(?<v>[^\r\n,;]+)", RegexOptions.Compiled);
    private static readonly Regex VramRe = new(@"(?i)(vram|video\s*memory)\s*[:=]\s*(?<v>[0-9\.]+\s*(?:mb|gb))", RegexOptions.Compiled);
    private static readonly Regex StartRe = new(@"(?i)\bStarting\b", RegexOptions.Compiled);
    private static readonly Regex DoneRe = new(@"(?i)\bDone\b", RegexOptions.Compiled);
    private static readonly Regex TimeRe = new(@"(?<t>\d{1,2}:\d{2}:\d{2}(?:[.,]\d{1,3})?)", RegexOptions.Compiled);
    // Real CSM: "[MOD] 104 mods active, 160 content items loaded"
    // Real CSM single line carrying both counts: "[MOD] 104 mods active, 160 content items loaded"
    private static readonly Regex ModContentRe = new(@"(?i)(?<m>\d+)\s+mods?\s+active\s*,\s*(?<c>\d+)\s+content\s+items?\s+loaded", RegexOptions.Compiled);
    private static readonly Regex ModCountRe = new(@"(?i)(?:\[MOD\]\s*)?(?:active\s*mods?|mods?\s*active|mods?\s*loaded|loaded\s*mods?)\s*[:=]?\s*(?<n>\d+)", RegexOptions.Compiled);
    private static readonly Regex ContentCountRe = new(@"(?i)(content\s+items?\s+loaded|content\s+items?|content|assets?|workshop\s*items?)\s*(?:count)?\s*[:=]?\s*(?<n>\d+)", RegexOptions.Compiled);
    private static readonly Regex ObjectsRe = new(@"(?i)(loaded\s*(?:game\s*)?objects?|objects?\s*loaded)\s*[:=]?\s*(?<n>\d+)", RegexOptions.Compiled);
    private static readonly Regex FrameGenFpsRe = new(@"(?i)\[CSMFrameGen\].*?(?:rendered|render)\s*fps\s*[:=]\s*(?<r>\d+).*?(?:displayed|display)\s*fps\s*[:=]\s*(?<d>\d+)", RegexOptions.Compiled);
    private static readonly Regex ResRe = new(@"(?i)(?<k>RenderRes|DisplayRes)\s*[:=]\s*(?<v>\d+\s*[xX]\s*\d+)", RegexOptions.Compiled);
    private static readonly Regex HarmonyRe = new(@"(?i)\bHarmony\b.*?\bpatch(?:ed|ing)?\b", RegexOptions.Compiled);
    // Real CSM counts: "Harmony patches: 10/10", "4/4 patches", "8/8 targets active"
    private static readonly Regex HarmonyCountRe = new(@"(?i)(?<n>\d+)\s*/\s*(?<t>\d+)\s*(?:harmony\s*)?(?:patches|patch|targets?\s+active)", RegexOptions.Compiled);
    private static readonly Regex HarmonyCountPrefixRe = new(@"(?i)harmony\s+patches\s*[:=]\s*(?<n>\d+)\s*/\s*(?<t>\d+)", RegexOptions.Compiled);
    private static readonly Regex ExceptionRe = new(@"(?i)(?<type>[A-Za-z_][A-Za-z0-9_.]*Exception|NullReferenceException)\s*:\s*(?<msg>[^\r\n]+)", RegexOptions.Compiled);
    private static readonly Regex StackFrameRe = new(@"(?i)\bat\s+(?<frame>[A-Za-z0-9_.]+)\s*\(", RegexOptions.Compiled);

    public static LogAnalysis AnalyzeFile(string path)
    {
        if (!File.Exists(path))
        {
            return new LogAnalysis { LogPath = path, Findings = [NotFoundFinding(path)] };
        }
        return Analyze(File.ReadAllText(path), path);
    }

    public static LogAnalysis Analyze(string text, string path = "")
    {
        var result = new LogAnalysis { LogPath = path };
        if (string.IsNullOrEmpty(text)) return result;

        var m = VersionRe.Match(text); if (m.Success) result.GameVersion = m.Groups["v"].Value.Trim();
        if (result.GameVersion == "unknown")
        {
            m = UnityVersionRe.Match(text); if (m.Success) result.GameVersion = m.Groups["v"].Value.Trim();
        }
        m = RendererRe.Match(text); if (m.Success) result.Gpu = CleanGpu(m.Groups["gpu"].Value);
        if (result.Gpu == "unknown")
        {
            m = GpuRe.Match(text); if (m.Success) result.Gpu = CleanGpu(m.Groups["v"].Value);
        }
        m = VramRe.Match(text); if (m.Success) result.Vram = m.Groups["v"].Value.Trim();
        // Prefer the combined CSM [MOD] line; fall back to individual patterns.
        m = ModContentRe.Match(text);
        if (m.Success)
        {
            int.TryParse(m.Groups["m"].Value, out int mods);
            int.TryParse(m.Groups["c"].Value, out int content);
            result.ActiveMods = mods; result.ActiveContent = content;
        }
        else
        {
            m = ModCountRe.Match(text); if (m.Success && int.TryParse(m.Groups["n"].Value, out int mods)) result.ActiveMods = mods;
            m = ContentCountRe.Match(text); if (m.Success && int.TryParse(m.Groups["n"].Value, out int content)) result.ActiveContent = content;
        }
        m = ObjectsRe.Match(text); if (m.Success && int.TryParse(m.Groups["n"].Value, out int objects)) result.LoadedObjects = objects;
        m = FrameGenFpsRe.Match(text);
        if (m.Success)
        {
            int.TryParse(m.Groups["r"].Value, out int rendered);
            int.TryParse(m.Groups["d"].Value, out int displayed);
            result.RenderedFps = rendered; result.DisplayedFps = displayed;
        }
        foreach (Match res in ResRe.Matches(text))
        {
            if (res.Groups["k"].Value.Equals("RenderRes", StringComparison.OrdinalIgnoreCase)) result.RenderRes = res.Groups["v"].Value;
            else result.DisplayRes = res.Groups["v"].Value;
        }

        // Count Harmony patch events, but prefer explicit x/y active counts when present.
        int patchEvents = HarmonyRe.Matches(text).Count;
        foreach (Match hc in HarmonyCountPrefixRe.Matches(text))
            if (int.TryParse(hc.Groups["n"].Value, out int active) && active > patchEvents) patchEvents = active;
        foreach (Match hc in HarmonyCountRe.Matches(text))
            if (int.TryParse(hc.Groups["n"].Value, out int active) && active > patchEvents) patchEvents = active;
        result.HarmonyPatchCount = patchEvents;

        // Startup timing: first Starting -> first following Done
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        DateTime? start = null;
        foreach (var line in lines)
        {
            var tm = TimeRe.Match(line);
            if (!tm.Success) continue;
            var rawTime = tm.Groups["t"].Value.Replace(',', '.');
            if (!TimeSpan.TryParseExact(rawTime, @"hh\:mm\:ss\.FFF", CultureInfo.InvariantCulture, out var ts)
                && !TimeSpan.TryParseExact(rawTime, @"hh\:mm\:ss", CultureInfo.InvariantCulture, out ts)) continue;
            if (StartRe.IsMatch(line) && start is null) start = DateTime.MinValue.Add(ts);
            else if (DoneRe.IsMatch(line) && start is not null)
            {
                result.StartupSeconds = (DateTime.MinValue.Add(ts) - start.Value).TotalSeconds;
                break;
            }
        }

        // Group repeated exceptions by (type + first stack frame)
        var groups = new Dictionary<string, (string type, string msg, string frame, int count)>(StringComparer.OrdinalIgnoreCase);
        foreach (Match ex in ExceptionRe.Matches(text))
        {
            string type = ex.Groups["type"].Value;
            string msg = ex.Groups["msg"].Value.Trim();
            int idx = ex.Index + ex.Length;
            string tail = text.Length > idx ? text.Substring(idx, Math.Min(2000, text.Length - idx)) : string.Empty;
            var sf = StackFrameRe.Match(tail);
            string frame = sf.Success ? sf.Groups["frame"].Value : "(no stack frame)";
            string signature = type + "|" + frame;
            if (groups.TryGetValue(signature, out var g)) groups[signature] = (g.type, g.msg, g.frame, g.count + 1);
            else groups[signature] = (type, msg, frame, 1);
        }

        foreach (var (sig, g) in groups.OrderByDescending(kv => kv.Value.count))
        {
            string title = g.frame.Contains("Raycaster.HoverLot_Patch2", StringComparison.OrdinalIgnoreCase)
                ? "Raycaster.HoverLot_Patch2 NullReferenceException storm"
                : g.msg.Contains("MaxFieldsPerBlock", StringComparison.OrdinalIgnoreCase) || g.frame.Contains("KeyedBlock", StringComparison.OrdinalIgnoreCase)
                    ? "MaxFieldsPerBlock KeyedBlock save overflow"
                    : g.type.Contains("MissingMethodException", StringComparison.OrdinalIgnoreCase)
                        ? "MissingMethodException (mod/game API mismatch)"
                        : $"{g.type} in {g.frame}";
            string rec = g.frame.Contains("Raycaster.HoverLot_Patch2", StringComparison.OrdinalIgnoreCase)
                ? "Disable the mod patching HoverLot_Patch2 or update it for the current game build."
                : g.msg.Contains("MaxFieldsPerBlock", StringComparison.OrdinalIgnoreCase)
                    ? "Reduce mod-added fields per block or split the save; remove field-heavy mods."
                    : g.type.Contains("MissingMethodException", StringComparison.OrdinalIgnoreCase)
                        ? "Update or disable the mod calling a removed game method."
                        : "Inspect the mod owning this stack frame and update or disable it.";
            result.Findings.Add(new DiagnosticFinding
            {
                Severity = g.count >= 10 ? FindingSeverity.Critical : g.count >= 3 ? FindingSeverity.Warning : FindingSeverity.Info,
                Category = "Exception", Title = title,
                Evidence = $"{g.type}: {g.msg} @ {g.frame} (x{g.count}) [{sig}]",
                Recommendation = rec, Count = g.count
            });
        }

        if (result.RenderedFps > result.DisplayedFps && result.DisplayedFps > 0)
            result.Findings.Add(new DiagnosticFinding
            {
                Severity = FindingSeverity.Warning, Category = "FrameGen",
                Title = "Synthetic frame-gen illusion: rendered FPS exceeds displayed FPS",
                Evidence = $"Rendered {result.RenderedFps} FPS vs displayed {result.DisplayedFps} FPS; RenderRes={result.RenderRes}, DisplayRes={result.DisplayRes}",
                Recommendation = "Treat displayed FPS as truth; disable XeSS MFG / CSM Frame Gen and test native render resolution before tuning mods."
            });

        if (result.HarmonyPatchCount >= 20)
            result.Findings.Add(new DiagnosticFinding
            {
                Severity = FindingSeverity.Warning, Category = "Harmony",
                Title = $"High Harmony patch pressure ({result.HarmonyPatchCount} patch log lines)",
                Evidence = $"{result.HarmonyPatchCount} Harmony patch events in log",
                Recommendation = "Audit enabled code mods with 'csm-skyve scan' and prune overlapping stacks."
            });

        if (result.StartupSeconds > 120)
            result.Findings.Add(new DiagnosticFinding
            {
                Severity = FindingSeverity.Warning, Category = "Startup",
                Title = $"Slow startup ({result.StartupSeconds:F1}s)",
                Evidence = $"Starting -> Done = {result.StartupSeconds:F1}s",
                Recommendation = "Disable nonessential content mods or clear shader cache."
            });

        result.Findings = [.. result.Findings.OrderByDescending(f => (int)f.Severity).ThenByDescending(f => f.Count)];
        return result;
    }

    private static string CleanGpu(string raw)
    {
        string s = raw.Trim();
        int paren = s.IndexOf('(');
        if (paren > 0) s = s[..paren].TrimEnd();
        return s.Length == 0 ? "unknown" : s;
    }

    private static DiagnosticFinding NotFoundFinding(string path) => new()
    {
        Severity = FindingSeverity.Info, Category = "Input",
        Title = "Log file not found", Evidence = path,
        Recommendation = "Pass --log <path> to a valid Player.log or Player-prev.log."
    };

    public static string ToJson(LogAnalysis analysis) => JsonSerializer.Serialize(analysis, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
}
