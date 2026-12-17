using System.Text.Json;
using System.Text.Json.Serialization;

namespace CsmSkyve.Core;

public enum ModSource { Workshop, Local }

public sealed class ModEntry
{
    public string Id { get; set; } = string.Empty;
    public string Folder { get; set; } = string.Empty;
    public string? WorkshopId { get; set; }
    public ModSource Source { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public List<string> DllFiles { get; set; } = [];
    public List<string> CsmpkgFiles { get; set; } = [];
    public long DiskSizeBytes { get; set; }
    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

public sealed class ModScanResult
{
    public string GameDir { get; set; } = string.Empty;
    public List<ModEntry> Mods { get; set; } = [];
    public List<string> DisabledEntries { get; set; } = [];
}

internal sealed class ModJsonModel
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("displayName")] public string? DisplayName { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("dllFiles")] public List<string>? DllFiles { get; set; }
    [JsonPropertyName("assemblies")] public List<string>? Assemblies { get; set; }
    [JsonPropertyName("csmpkgFiles")] public List<string>? CsmpkgFiles { get; set; }
}

public static class ModScanner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Default CSM data directory under %LOCALAPPDATA%Low.</summary>
    public static string DefaultGameDir()
    {
        string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(local))
        {
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Low");
        }
        return Path.Combine(local, "Andy Sztark", "Citystate Metropolis");
    }

    public static ModScanResult Scan(string gameDir)
    {
        var result = new ModScanResult { GameDir = gameDir };
        var disabled = ReadDisabled(Path.Combine(gameDir, "Mods", "disabled.txt"));
        result.DisabledEntries = disabled;

        ScanSource(result, Path.Combine(gameDir, "workshop", "content", "2828020"), ModSource.Workshop, disabled);
        ScanSource(result, Path.Combine(gameDir, "Mods"), ModSource.Local, disabled);
        result.Mods.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return result;
    }

    private static List<string> ReadDisabled(string path)
    {
        var entries = new List<string>();
        if (!File.Exists(path)) return entries;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//")) continue;
            entries.Add(line);
        }
        return entries;
    }

    private static void ScanSource(ModScanResult result, string root, ModSource source, List<string> disabled)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
        {
            var manifest = Path.Combine(dir, "mod.json");
            if (!File.Exists(manifest)) continue;
            ModJsonModel? model;
            try
            {
                model = JsonSerializer.Deserialize<ModJsonModel>(File.ReadAllText(manifest), JsonOptions);
            }
            catch (JsonException)
            {
                model = null;
            }
            var folder = Path.GetFileName(dir);
            string id = model?.Id ?? (source == ModSource.Workshop ? "ws:" + folder : "local:" + folder);
            string? workshopId = source == ModSource.Workshop ? folder : null;
            var disabledKey = source == ModSource.Workshop ? "ws:" + folder : "local:" + folder;
            bool enabled = !disabled.Any(e => string.Equals(Normalize(e), Normalize(disabledKey), StringComparison.OrdinalIgnoreCase)
                                              || string.Equals(Normalize(e), Normalize(id), StringComparison.OrdinalIgnoreCase));

            long size = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(f);
                    size += info.Length;
                }
            }
            catch (IOException) { /* best effort */ }
            catch (UnauthorizedAccessException) { /* best effort */ }

            result.Mods.Add(new ModEntry
            {
                Id = id,
                Folder = folder,
                WorkshopId = workshopId,
                Source = source,
                Name = FirstNonEmpty(model?.DisplayName, model?.Name, id),
                Author = FirstNonEmpty(model?.Author, "unknown"),
                Version = FirstNonEmpty(model?.Version, "unknown"),
                DllFiles = (model?.DllFiles ?? model?.Assemblies ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                CsmpkgFiles = (model?.CsmpkgFiles ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                DiskSizeBytes = size,
                Enabled = enabled
            });
        }
    }

    private static string Normalize(string s) => s.Trim().TrimStart('#').Replace('/', '\\').TrimEnd('\\');
    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values) if (!string.IsNullOrWhiteSpace(v)) return v;
        return string.Empty;
    }

    public static List<string> DisabledKeysFor(IEnumerable<ModEntry> mods)
    {
        return mods.Where(m => !m.Enabled)
            .Select(m => m.Source == ModSource.Workshop && m.WorkshopId is not null ? "ws:" + m.WorkshopId : "local:" + m.Folder)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
