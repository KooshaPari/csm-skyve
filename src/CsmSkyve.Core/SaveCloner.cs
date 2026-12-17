using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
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

/// <summary>saveInfo.csm is a binary MemoryPack blob in real CSM saves; never rewrite it as text.</summary>
public sealed class BinarySaveInfoException : IOException
{
    public string SaveInfoPath { get; }
    public BinarySaveInfoException(string path)
        : base($"saveInfo.csm is binary (MemoryPack), not JSON. Refusing to rewrite it with text replacement: {path}. Provide a configured CsmSaveRenamer CLI (CSM_SAVE_RENAMER) that understands the binary format, or rename the city in-game.")
    {
        SaveInfoPath = path;
    }
}

public static class SaveCloner
{
    /// <summary>Environment variable naming an optional CLI that can rename a city in a binary save.</summary>
    public const string RenamerEnvVar = "CSM_SAVE_RENAMER";

    /// <summary>Safe helper: clone Saves\src to Saves\dst, rewrite SaveInfo.cityName (JSON saves only), verify source hash unchanged.</summary>
    public static CloneResult Clone(string gameDir, string src, string dst, string newCityName) =>
        Clone(gameDir, src, dst, newCityName, null);

    /// <summary>
    /// Clone with an optional CsmSaveRenamer executable path. It receives the cloned saveInfo.csm
    /// path and the new city name and must perform the binary-safe rename itself.
    /// </summary>
    public static CloneResult Clone(string gameDir, string src, string dst, string newCityName, string? saveRenamerPath)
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
        try
        {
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
                byte[] bytes = File.ReadAllBytes(saveInfo);
                if (IsBinarySaveInfo(bytes))
                {
                    string? renamer = !string.IsNullOrWhiteSpace(saveRenamerPath)
                        ? saveRenamerPath
                        : Environment.GetEnvironmentVariable(RenamerEnvVar);
                    if (string.IsNullOrWhiteSpace(renamer) || !File.Exists(renamer))
                        throw new BinarySaveInfoException(saveInfo);
                    InvokeRenamer(renamer, saveInfo, newCityName);
                }
                else
                {
                    var doc = JsonSerializer.Deserialize<SaveInfoModel>(Encoding.UTF8.GetString(bytes)) ?? new SaveInfoModel();
                    doc.CityNameDotted = newCityName;
                    doc.CityName = newCityName;
                    doc.CityNameUpper = newCityName;
                    File.WriteAllText(saveInfo, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
                }
            }

            result.SourceSha256After = HashDirectory(source);
            if (!result.SourceUnchanged) throw new IOException("Source save changed during clone; destination left in place for inspection.");
            return result;
        }
        catch
        {
            // Never leave a half-cloned destination that looks valid.
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            throw;
        }
    }

    /// <summary>
    /// A JSON save begins (ignoring BOM/whitespace) with '{' and is valid UTF-8.
    /// Anything else, including MemoryPack's binary header, is treated as binary.
    /// </summary>
    public static bool IsBinarySaveInfo(byte[] bytes)
    {
        if (bytes is null || bytes.Length == 0) return true;
        int i = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) i = 3;
        while (i < bytes.Length && (bytes[i] == (byte)' ' || bytes[i] == (byte)'\r' || bytes[i] == (byte)'\n' || bytes[i] == (byte)'\t')) i++;
        if (i >= bytes.Length || bytes[i] != (byte)'{') return true;
        try { _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return true; }
        return false;
    }

    private static void InvokeRenamer(string renamer, string saveInfoPath, string newCityName)
    {
        var psi = new ProcessStartInfo(renamer)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(saveInfoPath);
        psi.ArgumentList.Add(newCityName);
        using var proc = Process.Start(psi) ?? throw new IOException($"Could not start CsmSaveRenamer: {renamer}");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new IOException($"CsmSaveRenamer failed (exit {proc.ExitCode}): {stderr.Trim()}\n{stdout.Trim()}");
    }

    private static string HashDirectory(string dir)
    {
        using var ms = new MemoryStream();
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(dir, file);
            var relBytes = Encoding.UTF8.GetBytes(rel);
            ms.Write(relBytes, 0, relBytes.Length);
            var bytes = File.ReadAllBytes(file);
            ms.Write(bytes, 0, bytes.Length);
        }
        return Convert.ToHexString(SHA256.HashData(ms.ToArray()));
    }
}
