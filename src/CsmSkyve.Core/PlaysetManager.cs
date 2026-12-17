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

    public static string DefaultDataDir()
    {
        string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(local))
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Low");
        return Path.Combine(local, "Andy Sztark", "Citystate Metropolis", "SkyvePlaysets");
    }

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
            DisabledEntries = disabledEntries.Select(e => e.Trim()).Where(e => e.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList()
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
