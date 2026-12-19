using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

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
    /// <summary>Description parsed from mod.json ("description"), empty when absent.</summary>
    public string Description { get; set; } = string.Empty;
    public List<string> DllFiles { get; set; } = [];
    public List<string> CsmpkgFiles { get; set; } = [];
    public long DiskSizeBytes { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>True when mod.json declares DLL files or the mod folder contains *.dll.</summary>
    [JsonIgnore]
    public bool HasCodeDll => DllFiles.Count > 0;

    /// <summary>True when mod.json declares *.csmpkg / Source assets or the folder contains them.</summary>
    [JsonIgnore]
    public bool HasAssets => CsmpkgFiles.Count > 0 || !string.IsNullOrWhiteSpace(AssetSource);

    /// <summary>Asset source path from mod.json ("Source"), empty when absent.</summary>
    public string AssetSource { get; set; } = string.Empty;

    /// <summary>Compatibility conflict severity for this mod derived from the live catalog.</summary>
    [JsonIgnore]
    public ConflictSeverity ConflictSeverity => CompatibilityCatalog.SeverityFor(this);

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

public enum ConflictSeverity { None, Info, Warning, Critical }

public sealed class ModScanResult
{
    public string GameDir { get; set; } = string.Empty;
    public List<string> WorkshopDirs { get; set; } = [];
    public List<ModEntry> Mods { get; set; } = [];
    public List<string> DisabledEntries { get; set; } = [];
}

internal sealed class ModJsonModel
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("displayName")] public string? DisplayName { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("Source")] public string? AssetSource { get; set; }
    [JsonPropertyName("dllFiles")] public List<string>? DllFiles { get; set; }
    [JsonPropertyName("assemblies")] public List<string>? Assemblies { get; set; }
    [JsonPropertyName("csmpkgFiles")] public List<string>? CsmpkgFiles { get; set; }
}

public static class ModScanner
{
    private const string WorkshopAppId = "2828020";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };
    private static readonly Regex VdfPathRe = new(@"""path""\s+""(?<p>[^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Default CSM data directory under %LOCALAPPDATA%Low.</summary>
    public static string DefaultGameDir()
    {
        string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(local))
            local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // CSM stores data in AppData\LocalLow, not AppData\Local. Convert the
        // trailing "Local" segment to "LocalLow" without ever doubling "Low".
        string normalized = local!.TrimEnd('\\', '/');
        if (OperatingSystem.IsWindows())
        {
            if (normalized.EndsWith("LocalLow", StringComparison.OrdinalIgnoreCase))
            {
                // Already LocalLow, keep as-is.
            }
            else if (normalized.EndsWith("Local", StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized[..^5] + "LocalLow";
            }
            else
            {
                normalized = Path.Combine(normalized, "Low");
            }
        }
        return Path.Combine(normalized, "Andy Sztark", "Citystate Metropolis");
    }

    /// <summary>Default Steam Workshop content directory for CSM (app 2828020).</summary>
    public static string DefaultWorkshopDir()
    {
        string pf86 = Env("ProgramFiles(x86)") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return Path.Combine(pf86, "Steam", "steamapps", "workshop", "content", WorkshopAppId);
    }

    public static ModScanResult Scan(string gameDir) => Scan(gameDir, null, discoverSteam: true);

    public static ModScanResult Scan(string gameDir, string? workshopDir) => Scan(gameDir, workshopDir, discoverSteam: true);

    /// <summary>
    /// Scan local mods plus every discoverable Steam Workshop content root.
    /// workshopDir is an explicit override; when omitted, the legacy in-game dir,
    /// the default Steam install and all libraryfolders.vdf libraries are probed.
    /// Set discoverSteam=false for isolated/test scans that must not read real Steam data.
    /// </summary>
    public static ModScanResult Scan(string gameDir, string? workshopDir, bool discoverSteam)
    {
        var result = new ModScanResult { GameDir = gameDir };
        var disabled = ReadDisabled(Path.Combine(gameDir, "Mods", "disabled.txt"));
        result.DisabledEntries = disabled;

        var workshopRoots = DiscoverWorkshopDirs(gameDir, workshopDir, discoverSteam);
        result.WorkshopDirs = [.. workshopRoots];
        var seenWorkshop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in workshopRoots)
            ScanSource(result, root, ModSource.Workshop, disabled, seenWorkshop);
        ScanSource(result, Path.Combine(gameDir, "Mods"), ModSource.Local, disabled);
        result.Mods.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return result;
    }

    /// <summary>Return all existing Workshop content roots, de-duplicated.</summary>
    public static IReadOnlyList<string> DiscoverWorkshopDirs(string gameDir, string? workshopDir) =>
        DiscoverWorkshopDirs(gameDir, workshopDir, discoverSteam: true);

    public static IReadOnlyList<string> DiscoverWorkshopDirs(string gameDir, string? workshopDir, bool discoverSteam)
    {
        var roots = new List<string>();

        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return;
            string full;
            try { full = Path.GetFullPath(candidate); }
            catch (ArgumentException) { return; }
            catch (NotSupportedException) { return; }
            if (roots.Any(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase))) return;
            if (Directory.Exists(full)) roots.Add(full);
        }

        // An explicit --workshop-dir is authoritative: use only that root.
        if (!string.IsNullOrWhiteSpace(workshopDir))
        {
            Add(workshopDir);
            return roots;
        }

        Add(Path.Combine(gameDir, "workshop", "content", WorkshopAppId));
        if (!discoverSteam) return roots;

        Add(DefaultWorkshopDir());
        string pf = Env("ProgramFiles") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Add(Path.Combine(pf, "Steam", "steamapps", "workshop", "content", WorkshopAppId));

        foreach (var steamRoot in SteamInstallRoots())
        {
            var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            foreach (var library in ParseLibraryFolders(vdf))
                Add(Path.Combine(library, "steamapps", "workshop", "content", WorkshopAppId));
        }
        return roots;
    }

    /// <summary>Parse quoted "path" entries from a Steam libraryfolders.vdf (VDF or JSON form).</summary>
    public static List<string> ParseLibraryFolders(string vdfPath)
    {
        var paths = new List<string>();
        if (!File.Exists(vdfPath)) return paths;
        try
        {
            foreach (Match m in VdfPathRe.Matches(File.ReadAllText(vdfPath)))
            {
                string raw = m.Groups["p"].Value.Replace("\\\\", "\\").Trim();
                if (raw.Length > 0 && !paths.Any(p => string.Equals(p, raw, StringComparison.OrdinalIgnoreCase)))
                    paths.Add(raw);
            }
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
        return paths;
    }

    private static string? Env(string name)
    {
        string? v = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    private static IEnumerable<string> SteamInstallRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string pf86 = Env("ProgramFiles(x86)") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pf = Env("ProgramFiles") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string local = Env("LOCALAPPDATA") ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(pf86)) roots.Add(Path.Combine(pf86, "Steam"));
        if (!string.IsNullOrWhiteSpace(pf)) roots.Add(Path.Combine(pf, "Steam"));
        if (!string.IsNullOrWhiteSpace(local)) roots.Add(Path.Combine(local, "Steam"));
        return roots;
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

    private static void ScanSource(ModScanResult result, string root, ModSource source, List<string> disabled, HashSet<string>? seen = null)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
        {
            var folder = Path.GetFileName(dir);
            if (seen is not null && !seen.Add(folder)) continue;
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
            string id = model?.Id ?? (source == ModSource.Workshop ? "ws:" + folder : "local:" + folder);
            string? workshopId = source == ModSource.Workshop ? folder : null;
            var disabledKey = source == ModSource.Workshop ? "ws:" + folder : "local:" + folder;
            bool enabled = !IsDisabled(disabled, disabledKey, id, source, folder);

            long size = 0;
            var dlls = new List<string>();
            var pkgs = new List<string>();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(f);
                    size += info.Length;
                    string rel = Path.GetRelativePath(dir, f);
                    string ext = Path.GetExtension(f);
                    if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)) dlls.Add(rel);
                    if (ext.Equals(".csmpkg", StringComparison.OrdinalIgnoreCase)) pkgs.Add(rel);
                }
            }
            catch (IOException) { /* best effort */ }
            catch (UnauthorizedAccessException) { /* best effort */ }

            var declaredDlls = (model?.DllFiles ?? model?.Assemblies ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var declaredPkgs = (model?.CsmpkgFiles ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // Manifest declarations and on-disk scanning are unioned: either source is evidence.
            var allDlls = declaredDlls.Concat(dlls).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var allPkgs = declaredPkgs.Concat(pkgs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            result.Mods.Add(new ModEntry
            {
                Id = id,
                Folder = folder,
                WorkshopId = workshopId,
                Source = source,
                // Real Workshop mod.json uses "title"; prefer it after displayName.
                Name = FirstNonEmpty(model?.DisplayName, model?.Title, model?.Name, id, folder),
                Author = FirstNonEmpty(model?.Author, "unknown"),
                Version = FirstNonEmpty(model?.Version, "unknown"),
                Description = FirstNonEmpty(model?.Description),
                AssetSource = FirstNonEmpty(model?.AssetSource),
                DllFiles = allDlls,
                CsmpkgFiles = allPkgs,
                DiskSizeBytes = size,
                Enabled = enabled
            });
        }
    }

    /// <summary>
    /// Match disabled.txt entries against a mod. Workshop entries accept "ws:&lt;id&gt;",
    /// the bare numeric id, or the manifest id, with optional leading '#' and either slash.
    /// </summary>
    private static bool IsDisabled(List<string> disabled, string key, string id, ModSource source, string folder)
    {
        if (disabled.Count == 0) return false;
        if (source == ModSource.Workshop)
        {
            var keys = new List<string> { key, id, folder }.Where(k => !string.IsNullOrWhiteSpace(k)).Select(Normalize).ToList();
            foreach (var entry in disabled)
            {
                string n = Normalize(entry);
                if (keys.Any(k => string.Equals(n, k, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }
        return disabled.Any(e => LocalEntryMatches(e, id, folder));
    }

    private static string Normalize(string s) => s.Trim().TrimStart('#').Replace('/', '\\').TrimEnd('\\');

    /// <summary>
    /// A local disabled entry may use the manifest id (local:&lt;id&gt;) even when the
    /// folder name differs (e.g. local:csm.civismetropolis vs folder civis.metropolis).
    /// Also accept a plain manifest id, and normalize dots away when comparing.
    /// </summary>
    private static bool LocalEntryMatches(string entry, string id, string folder)
    {
        string e = Normalize(entry);
        foreach (var candidate in new[] { id, folder })
        {
            string c = Normalize(candidate);
            if (string.Equals(e, "local:" + c, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(e, c, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(e.Replace(".", ""), c.Replace(".", ""), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values) if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        return string.Empty;
    }

    public static List<string> DisabledKeysFor(IEnumerable<ModEntry> mods)
    {
        return mods.Where(m => !m.Enabled)
            .Select(m => m.Source == ModSource.Workshop && m.WorkshopId is not null ? "ws:" + m.WorkshopId : "local:" + m.Folder)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
