using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CsmSkyve.Core;

public sealed class CloneResult
{
    public string Source { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public string SourceSha256Before { get; set; } = string.Empty;
    public string SourceSha256After { get; set; } = string.Empty;
    public string NewCityName { get; set; } = string.Empty;
    public bool SourceUnchanged => string.Equals(SourceSha256Before, SourceSha256After, StringComparison.OrdinalIgnoreCase);
    public List<string> Files { get; set; } = [];
}

internal sealed class SaveInfoModel
{
    [JsonPropertyName("SaveInfo.cityName")] public string? CityNameDotted { get; set; }
    [JsonPropertyName("cityName")] public string? CityName { get; set; }
    [JsonPropertyName("CityName")] public string? CityNameUpper { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public static class SaveCloner
{
    /// <summary>Safe helper: clone Saves\src to Saves\dst, rewrite SaveInfo.cityName, verify source hash unchanged.</summary>
    public static CloneResult Clone(string gameDir, string src, string dst, string newCityName)
    {
        if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dst))
            throw new ArgumentException("Source and destination save names are required.");
        if (src.Contains("..") || dst.Contains("..") || src.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || dst.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Invalid save name.");

        string saves = Path.Combine(gameDir, "Saves");
        string source = Path.Combine(saves, src);
        string destination = Path.Combine(saves, dst);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException($"Source save not found: {source}");
        if (Directory.Exists(destination)) throw new IOException($"Destination already exists: {destination}");

        var result = new CloneResult { Source = source, Destination = destination, NewCityName = newCityName };
        result.SourceSha256Before = HashDirectory(source);

        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(source, file);
            string target = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
            result.Files.Add(rel);
        }

        string saveInfo = Path.Combine(destination, "saveInfo.csm");
        if (File.Exists(saveInfo))
        {
            var doc = JsonSerializer.Deserialize<SaveInfoModel>(File.ReadAllText(saveInfo)) ?? new SaveInfoModel();
            doc.CityNameDotted = newCityName;
            doc.CityName = newCityName;
            doc.CityNameUpper = newCityName;
            File.WriteAllText(saveInfo, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
        }

        result.SourceSha256After = HashDirectory(source);
        if (!result.SourceUnchanged) throw new IOException("Source save changed during clone; destination left in place for inspection.");
        return result;
    }

    private static string HashDirectory(string dir)
    {
        using var ms = new MemoryStream();
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(dir, file);
            var relBytes = System.Text.Encoding.UTF8.GetBytes(rel);
            ms.Write(relBytes, 0, relBytes.Length);
            var bytes = File.ReadAllBytes(file);
            ms.Write(bytes, 0, bytes.Length);
        }
        return Convert.ToHexString(SHA256.HashData(ms.ToArray()));
    }
}
