using System.Text.Json;
using System.Text.Json.Serialization;

namespace CsmSkyve.Core;

public sealed class Playset
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("disabledEntries")] public List<string> DisabledEntries { get; set; } = [];
    [JsonPropertyName("createdUtc")] public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlaysetDiff
{
    public string Left { get; set; } = string.Empty;
    public string Right { get; set; } = string.Empty;
    public List<string> OnlyInLeft { get; set; } = [];
    public List<string> OnlyInRight { get; set; } = [];
}

public sealed class ApplyResult
{
    public bool DryRun { get; set; }
    public string DisabledPath { get; set; } = string.Empty;
    public string? BackupPath { get; set; }
    public List<string> WrittenEntries { get; set; } = [];
    public bool RolledBack { get; set; }
    public string Message { get; set; } = string.Empty;
}

public static class PlaysetManager
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    /// <summary>Built-in preset: baseline before Performance-Clean changes.</summary>
    public const string PrePerfBaseline = "PrePerfBaseline";
    /// <summary>Built-in preset: performance-clean set with PlotPlus disabled.</summary>
    public const string PerfCleanNoPlotPlus = "PerfClean_NoPlotPlus";
    /// <summary>Built-in preset: optimality suite only.</summary>
    public const string OptimalitySuiteOnly = "OptimalitySuiteOnly";

    private static readonly string[] BuiltInPresetNames = [PrePerfBaseline, PerfCleanNoPlotPlus, OptimalitySuiteOnly];

    /// <summary>Disabled keys that make up the performance-clean preset (PlotPlus + hotkey/visual overlap removals).</summary>
    private static readonly string[] PerfCleanKeys =
    [
        // PlotPlus NRE culprit (Workshop IDs resolved by title at Ensure time when possible).
        "title:plots plus", "title:plotplus",
        // Superseded legacy mods.
        "local:csm.realeconomy", "local:csm.signalcontrol", "local:csm.civicpulse", "local:csm.dynamicworld"
    ];

    /// <summary>Disabled keys for Optimality Suite only: everything except the optimality suite.</summary>
    private static readonly string[] OptimalityKeepPrefixes =
    [
        "csm.optimality", "csm.logisticsmobility", "csm.statecraftpulse", "civis.metropolis"
    ];

    public static string DefaultDataDir() => Path.Combine(ModScanner.DefaultGameDir(), "SkyvePlaysets");

    private static string PathFor(string dataDir, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains(".."))
            throw new ArgumentException("Invalid playset name.", nameof(name));
        return Path.Combine(dataDir, name + ".json");
    }

    public static IReadOnlyList<string> List(string dataDir)
    {
        if (!Directory.Exists(dataDir)) return [];
        return Directory.EnumerateFiles(dataDir, "*.json").Select(Path.GetFileNameWithoutExtension)
            .Where(n => n is not null).Select(n => n!).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static Playset? Load(string dataDir, string name)
    {
        string path = PathFor(dataDir, name);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<Playset>(File.ReadAllText(path), JsonOpts) ?? null;
    }

    public static Playset Save(string dataDir, string name, IEnumerable<string> disabledEntries, string description = "")
    {
        Directory.CreateDirectory(dataDir);
        var set = new Playset
        {
            Name = name, Description = description,
            DisabledEntries = NormalizeEntries(disabledEntries)
        };
        string json = JsonSerializer.Serialize(set, JsonOpts);
        string path = PathFor(dataDir, name);
        string tmp = path + ".tmp";
        try
        {
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch (IOException) { /* best effort */ }
            }
            throw;
        }
        return set;
    }

    private static List<string> NormalizeEntries(IEnumerable<string> entries) =>
        entries.Select(e => e.Trim()).Where(e => e.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Rename a playset in place (atomic move), keeping its content and metadata.</summary>
    public static Playset Rename(string dataDir, string oldName, string newName)
    {
        var set = Load(dataDir, oldName) ?? throw new FileNotFoundException($"Playset '{oldName}' not found.");
        string oldPath = PathFor(dataDir, oldName);
        string newPath = PathFor(dataDir, newName);
        if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase)) return set;
        if (File.Exists(newPath)) throw new IOException($"Playset '{newName}' already exists.");
        set.Name = newName;
        string json = JsonSerializer.Serialize(set, JsonOpts);
        string tmp = newPath + ".tmp";
        try
        {
            File.WriteAllText(tmp, json);
            File.Move(tmp, newPath, overwrite: false);
            File.Delete(oldPath);
        }
        catch
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch (IOException) { /* best effort */ }
            }
            throw;
        }
        return set;
    }

    /// <summary>Delete a playset. Returns true when a file was removed.</summary>
    public static bool Delete(string dataDir, string name)
    {
        string path = PathFor(dataDir, name);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>Clone an existing playset under a new name.</summary>
    public static Playset Clone(string dataDir, string sourceName, string newName)
    {
        var set = Load(dataDir, sourceName) ?? throw new FileNotFoundException($"Playset '{sourceName}' not found.");
        return Save(dataDir, newName, set.DisabledEntries, $"Clone of {sourceName}: {set.Description}");
    }

    /// <summary>Serialize a playset to a JSON string for export.</summary>
    public static string ExportPlaysetJson(string dataDir, string name)
    {
        var set = Load(dataDir, name) ?? throw new FileNotFoundException($"Playset '{name}' not found.");
        return JsonSerializer.Serialize(set, JsonOpts);
    }

    /// <summary>Import a playset JSON string. When overwrite is false, a duplicate name fails.</summary>
    public static Playset ImportPlaysetJson(string dataDir, string json, bool overwrite = false)
    {
        var set = JsonSerializer.Deserialize<Playset>(json, JsonOpts)
            ?? throw new ArgumentException("Invalid playset JSON.", nameof(json));
        if (string.IsNullOrWhiteSpace(set.Name))
            throw new ArgumentException("Playset JSON has no name.", nameof(json));
        string path = PathFor(dataDir, set.Name);
        if (File.Exists(path) && !overwrite)
            throw new IOException($"Playset '{set.Name}' already exists.");
        set.DisabledEntries = NormalizeEntries(set.DisabledEntries);
        return Save(dataDir, set.Name, set.DisabledEntries, set.Description);
    }

    /// <summary>
    /// Ensure built-in presets exist without ever touching Mods/disabled.txt.
    /// Presets are written only into the SkyvePlaysets data directory.
    /// </summary>
    public static IReadOnlyList<string> EnsureBuiltInPresets(string dataDir, IEnumerable<ModEntry>? mods = null)
    {
        Directory.CreateDirectory(dataDir);
        var existing = List(dataDir);
        var result = new List<string>();

        var all = mods?.ToList() ?? [];
        var current = ReadCurrentDisabledFromDataDir(dataDir, all);

        if (!existing.Contains(PrePerfBaseline, StringComparer.OrdinalIgnoreCase))
        {
            Save(dataDir, PrePerfBaseline, current,
                "Baseline snapshot of the current disabled set before performance-clean changes.");
            result.Add(PrePerfBaseline);
        }
        if (!existing.Contains(PerfCleanNoPlotPlus, StringComparer.OrdinalIgnoreCase))
        {
            var entries = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
            foreach (var m in all)
            {
                string name = m.DisplayName;
                if (PerfCleanKeys.Any(k => k.StartsWith("title:", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains(k["title:".Length..], StringComparison.OrdinalIgnoreCase)))
                    entries.Add(DisabledKey(m));
            }
            foreach (var k in PerfCleanKeys.Where(k => !k.StartsWith("title:", StringComparison.OrdinalIgnoreCase)))
                entries.Add(k);
            Save(dataDir, PerfCleanNoPlotPlus, entries,
                "Performance-clean preset: PlotPlus and redundant legacy code mods disabled.");
            result.Add(PerfCleanNoPlotPlus);
        }
        if (!existing.Contains(OptimalitySuiteOnly, StringComparer.OrdinalIgnoreCase))
        {
            var entries = all.Where(m => !OptimalityKeepPrefixes.Any(p =>
                    m.Id.Contains(p, StringComparison.OrdinalIgnoreCase) ||
                    m.DisplayName.Contains(p, StringComparison.OrdinalIgnoreCase)))
                .Select(DisabledKey).ToList();
            entries.AddRange(current);
            Save(dataDir, OptimalitySuiteOnly, entries,
                "Optimality suite only: everything outside the optimality/logistics/civis stack disabled.");
            result.Add(OptimalitySuiteOnly);
        }
        return result;
    }

    private static List<string> ReadCurrentDisabledFromDataDir(string dataDir, IReadOnlyList<ModEntry> mods)
    {
        // Derive a minimal baseline from supplied mods; never read or write the live disabled.txt here.
        return mods.Where(m => !m.Enabled).Select(DisabledKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string DisabledKey(ModEntry m) => m.Source == ModSource.Workshop && !string.IsNullOrWhiteSpace(m.WorkshopId)
        ? "ws:" + m.WorkshopId
        : "local:" + m.Folder;

    public static PlaysetDiff Diff(string dataDir, string a, string b)
    {
        var left = Load(dataDir, a) ?? throw new FileNotFoundException($"Playset '{a}' not found.");
        var right = Load(dataDir, b) ?? throw new FileNotFoundException($"Playset '{b}' not found.");
        return new PlaysetDiff
        {
            Left = a, Right = b,
            OnlyInLeft = left.DisabledEntries.Except(right.DisabledEntries, StringComparer.OrdinalIgnoreCase).ToList(),
            OnlyInRight = right.DisabledEntries.Except(left.DisabledEntries, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    /// <summary>Diff a playset against the current live disabled state (read-only).</summary>
    public static PlaysetDiff DiffAgainstCurrent(string dataDir, string name, IEnumerable<string> current)
    {
        var set = Load(dataDir, name) ?? throw new FileNotFoundException($"Playset '{name}' not found.");
        var now = NormalizeEntries(current);
        return new PlaysetDiff
        {
            Left = name, Right = "(current)",
            OnlyInLeft = set.DisabledEntries.Except(now, StringComparer.OrdinalIgnoreCase).ToList(),
            OnlyInRight = now.Except(set.DisabledEntries, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    /// <summary>Current disabled.txt state as entries, for snapshotting.</summary>
    public static List<string> ReadCurrentDisabled(string gameDir)
    {
        string path = Path.Combine(gameDir, "Mods", "disabled.txt");
        if (!File.Exists(path)) return [];
        return File.ReadLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
    }

    /// <summary>Transactional apply: timestamped .bak, atomic-ish write, verify, rollback on failure.</summary>
    public static ApplyResult Apply(string dataDir, string name, string gameDir, bool dryRun = false)
    {
        var set = Load(dataDir, name) ?? throw new FileNotFoundException($"Playset '{name}' not found.");
        string disabledPath = Path.Combine(gameDir, "Mods", "disabled.txt");
        var result = new ApplyResult { DryRun = dryRun, DisabledPath = disabledPath, WrittenEntries = [.. set.DisabledEntries] };

        if (dryRun)
        {
            result.Message = $"DRY RUN: would write {set.DisabledEntries.Count} entr(ies) to {disabledPath}";
            return result;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(disabledPath)!);
        string? backup = null;
        string? original = File.Exists(disabledPath) ? File.ReadAllText(disabledPath) : null;
        try
        {
            if (original is not null)
            {
                backup = disabledPath + "." + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + ".bak";
                File.Copy(disabledPath, backup, overwrite: false);
                result.BackupPath = backup;
            }
            string content = string.Join(Environment.NewLine, set.DisabledEntries) + Environment.NewLine;
            File.WriteAllText(disabledPath, content);
            var written = File.ReadLines(disabledPath).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (!written.OrderBy(e => e, StringComparer.Ordinal).SequenceEqual(set.DisabledEntries.OrderBy(e => e, StringComparer.Ordinal), StringComparer.Ordinal))
                throw new IOException("Verification failed after write; rolling back.");
            result.Message = $"Applied '{name}' ({written.Count} entries); backup: {backup ?? "(none, file did not exist)"}";
        }
        catch (Exception ex)
        {
            if (original is not null) File.WriteAllText(disabledPath, original);
            else if (File.Exists(disabledPath)) File.Delete(disabledPath);
            result.RolledBack = true;
            result.Message = $"Apply failed and was rolled back: {ex.Message}";
        }
        return result;
    }
}
