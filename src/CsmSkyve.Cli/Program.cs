using System.Diagnostics;
using System.Text.Json;
using CsmSkyve.Core;

namespace CsmSkyve.Cli;

public static class CliProgram
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static int Main(string[] args) => Run(args, Console.Out);

    public static int Run(string[] args, TextWriter output)
    {
        try
        {
            if (args.Length == 0) { PrintUsage(output); return 0; }
            bool json = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
            string gameDir = Option(args, "--game-dir") ?? ModScanner.DefaultGameDir();
            string? workshopDir = Option(args, "--workshop-dir");
            string dataDir = Option(args, "--data-dir") ?? PlaysetManager.DefaultDataDir();
            bool dryRun = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
            var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal) && !IsValueOfOption(args, a)).ToList();
            if (positional.Count == 0) { PrintUsage(output); return 0; }

            return positional[0].ToLowerInvariant() switch
            {
                "scan" => CmdScan(output, gameDir, workshopDir, json),
                "log-audit" => CmdLogAudit(output, json, Option(args, "--log")),
                "playset" => CmdPlayset(output, positional, dataDir, gameDir, json, dryRun),
                "launch" => CmdLaunch(output, Option(args, "--mode"), dryRun, json, positional),
                _ => Unknown(output, positional[0])
            };
        }
        catch (Exception ex)
        {
            output.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static int CmdScan(TextWriter output, string gameDir, string? workshopDir, bool json)
    {
        var scan = ModScanner.Scan(gameDir, workshopDir);
        var findings = CompatibilityCatalog.Analyze(scan.Mods);
        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(new { scan, findings }, JsonOpts));
            return 0;
        }
        output.WriteLine($"CSM directory: {scan.GameDir}");
        output.WriteLine($"Workshop dirs: {(scan.WorkshopDirs.Count == 0 ? "(none found)" : string.Join("; ", scan.WorkshopDirs))}");
        output.WriteLine($"Mods found: {scan.Mods.Count} (enabled: {scan.Mods.Count(m => m.Enabled)}; workshop: {scan.Mods.Count(m => m.Source == ModSource.Workshop)}; local: {scan.Mods.Count(m => m.Source == ModSource.Local)})");
        output.WriteLine();
        Table(output, ["ID", "SOURCE", "ENABLED", "NAME", "VERSION", "SIZE(MB)"],
            scan.Mods.Select(m => new[]
            {
                m.Id, m.Source.ToString(), m.Enabled ? "yes" : "no", m.DisplayName, m.Version,
                (m.DiskSizeBytes / 1048576.0).ToString("F1")
            }));
        output.WriteLine();
        if (findings.Count == 0) output.WriteLine("Compatibility: no findings.");
        else foreach (var f in findings)
            output.WriteLine($"[{f.Severity}] {f.Rule}: {f.Title}\n  Mods: {string.Join(", ", f.Mods)}\n  Fix: {f.Recommendation}");
        return 0;
    }

    private static int CmdLogAudit(TextWriter output, bool json, string? logPath)
    {
        string path = logPath ?? Path.Combine(ModScanner.DefaultGameDir(), "Player.log");
        var analysis = PlayerLogAnalyzer.AnalyzeFile(path);
        if (json) { output.WriteLine(PlayerLogAnalyzer.ToJson(analysis)); return 0; }
        output.WriteLine($"Log: {analysis.LogPath}");
        output.WriteLine($"Game: {analysis.GameVersion} | GPU: {analysis.Gpu} | VRAM: {analysis.Vram}");
        output.WriteLine($"Startup: {analysis.StartupSeconds:F1}s | Active mods: {analysis.ActiveMods} | Content: {analysis.ActiveContent} | Objects: {analysis.LoadedObjects}");
        output.WriteLine($"Harmony patch events: {analysis.HarmonyPatchCount}");
        output.WriteLine($"FrameGen: rendered {analysis.RenderedFps} FPS / displayed {analysis.DisplayedFps} FPS | RenderRes={analysis.RenderRes} DisplayRes={analysis.DisplayRes}");
        output.WriteLine();
        if (analysis.Findings.Count == 0) output.WriteLine("No diagnostic findings.");
        else foreach (var f in analysis.Findings)
            output.WriteLine($"[{f.Severity}] {f.Category}: {f.Title}\n  Evidence: {f.Evidence}\n  Fix: {f.Recommendation}\n");
        return 0;
    }

    private static int CmdPlayset(TextWriter output, List<string> pos, string dataDir, string gameDir, bool json, bool dryRun)
    {
        if (pos.Count < 2) { output.WriteLine("Usage: playset list | save <name> | diff <a,b> | apply <name> [--dry-run]"); return 1; }
        string action = pos[1].ToLowerInvariant();
        switch (action)
        {
            case "list":
                var names = PlaysetManager.List(dataDir);
                if (json) output.WriteLine(JsonSerializer.Serialize(names, JsonOpts));
                else output.WriteLine(names.Count == 0 ? "(no playsets)" : string.Join(Environment.NewLine, names));
                return 0;
            case "save":
                if (pos.Count < 3) { output.WriteLine("Usage: playset save <name>"); return 1; }
                var entries = PlaysetManager.ReadCurrentDisabled(gameDir);
                var saved = PlaysetManager.Save(dataDir, pos[2], entries);
                if (json) output.WriteLine(JsonSerializer.Serialize(saved, JsonOpts));
                else output.WriteLine($"Saved '{saved.Name}' ({saved.DisabledEntries.Count} disabled entries) to {dataDir}");
                return 0;
            case "diff":
                if (pos.Count < 3) { output.WriteLine("Usage: playset diff <a,b>"); return 1; }
                var parts = pos[2].Split(',', 2);
                if (parts.Length != 2) { output.WriteLine("Usage: playset diff <a,b>"); return 1; }
                var diff = PlaysetManager.Diff(dataDir, parts[0].Trim(), parts[1].Trim());
                if (json) output.WriteLine(JsonSerializer.Serialize(diff, JsonOpts));
                else
                {
                    output.WriteLine($"Only in {diff.Left}: {string.Join(", ", diff.OnlyInLeft.Count > 0 ? diff.OnlyInLeft : ["(none)"])}");
                    output.WriteLine($"Only in {diff.Right}: {string.Join(", ", diff.OnlyInRight.Count > 0 ? diff.OnlyInRight : ["(none)"])}");
                }
                return 0;
            case "apply":
                if (pos.Count < 3) { output.WriteLine("Usage: playset apply <name> [--dry-run]"); return 1; }
                var result = PlaysetManager.Apply(dataDir, pos[2], gameDir, dryRun);
                if (json) output.WriteLine(JsonSerializer.Serialize(result, JsonOpts));
                else output.WriteLine(result.Message);
                return result.RolledBack ? 1 : 0;
            default:
                output.WriteLine($"Unknown playset action: {action}"); return 1;
        }
    }

    private static int CmdLaunch(TextWriter output, string? mode, bool dryRun, bool json, List<string> pos)
    {
        mode = (mode ?? "normal").ToLowerInvariant();
        if (mode is not ("normal" or "no-code-mods" or "nomods")) { output.WriteLine($"Unknown launch mode: {mode}"); return 1; }
        string uri = "steam://rungameid/2828020";
        string flags = mode switch
        {
            "no-code-mods" => "-skyve-no-code-mods",
            "nomods" => "-skyve-nomods",
            _ => ""
        };
        if (dryRun)
        {
            if (json) output.WriteLine(JsonSerializer.Serialize(new { uri, flags, dryRun = true, launched = false }, JsonOpts));
            else output.WriteLine($"DRY RUN: would open {uri} {flags}".TrimEnd());
            return 0;
        }
        try
        {
            var psi = new ProcessStartInfo(uri + (flags.Length > 0 ? " " + flags : "")) { UseShellExecute = true };
            Process.Start(psi);
            if (json) output.WriteLine(JsonSerializer.Serialize(new { uri, flags, dryRun = false, launched = true }, JsonOpts));
            else output.WriteLine($"Launched {uri} {flags}".TrimEnd());
            return 0;
        }
        catch (Exception ex) { output.WriteLine($"Launch failed: {ex.Message}"); return 1; }
    }

    private static string? Option(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }
    private static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--game-dir", "--workshop-dir", "--data-dir", "--log", "--mode"
    };

    private static bool IsValueOfOption(string[] args, string arg)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (ValueOptions.Contains(args[i]) && ReferenceEquals(args[i + 1], arg)) return true;
        return false;
    }
    private static int Unknown(TextWriter output, string cmd) { output.WriteLine($"Unknown command: {cmd}"); PrintUsage(output); return 1; }
    private static void PrintUsage(TextWriter output)
    {
        output.WriteLine("csm-skyve - Skyve-style CSM mod diagnosis");
        output.WriteLine("  scan [--game-dir DIR] [--workshop-dir DIR] [--json]");
        output.WriteLine("  log-audit [--log PATH] [--json]");
        output.WriteLine("  playset list | save <name> | diff <a,b> | apply <name> [--dry-run] [--data-dir DIR] [--game-dir DIR] [--json]");
        output.WriteLine("  launch [--mode normal|no-code-mods|nomods] [--dry-run] [--json]");
        output.WriteLine("Global options: --game-dir DIR --workshop-dir DIR --data-dir DIR --json --dry-run");
    }
    private static void Table(TextWriter output, string[] headers, IEnumerable<string[]> rows)
    {
        var all = new List<string[]> { headers };
        all.AddRange(rows);
        int nameIndex = Array.IndexOf(headers, "NAME");
        int[] widths = Enumerable.Range(0, headers.Length)
            .Select(i => i == nameIndex ? Math.Min(42, all.Max(r => r[i].Length)) : all.Max(r => r[i].Length))
            .ToArray();
        output.WriteLine(string.Join(" | ", headers.Select((h, i) => h.PadRight(widths[i]))));
        output.WriteLine(string.Join("-+-", widths.Select(w => new string('-', w))));
        foreach (var row in rows)
        {
            var cells = row.Select((c, i) => c.Length <= widths[i] ? c.PadRight(widths[i]) : c[..(widths[i] - 1)] + "…");
            output.WriteLine(string.Join(" | ", cells));
        }
    }
}
