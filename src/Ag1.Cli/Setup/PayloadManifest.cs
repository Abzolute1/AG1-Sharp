using System.Security.Cryptography;
using System.Text.Json;

namespace Ag1.Cli.Setup;

/// <summary>
/// A payload's <c>manifest.json</c> (P8.4 contracts 5 and 6; plan revision 123, H2): one object of relative path → SHA-256 in
/// lower-case hex, every file of the payload but the manifest itself, and nothing else.
/// </summary>
internal static class PayloadManifest
{
    /// <summary>The most files a manifest may list.</summary>
    public const int MaxFiles = 4_096;

    /// <summary>
    /// The files of the payload in <paramref name="directory"/>, by relative path, when every one matches the manifest and the
    /// manifest names every one; otherwise the problems, each in words.
    /// </summary>
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> Problems) Verify(string directory)
    {
        string manifestPath = Path.Combine(directory, SetupLayout.ManifestFile);
        if (!File.Exists(manifestPath))
        {
            return ([], [$"{SetupLayout.ManifestFile} is missing from {directory}"]);
        }

        Dictionary<string, string> expected;
        try
        {
            expected = Read(File.ReadAllBytes(manifestPath));
        }
        catch (JsonException error)
        {
            return ([], [$"{SetupLayout.ManifestFile} is not a manifest: {error.Message}"]);
        }
        catch (FormatException error)
        {
            return ([], [$"{SetupLayout.ManifestFile} is not a manifest: {error.Message}"]);
        }

        var problems = new List<string>();
        string[] present =
        [
            .. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
                .Where(static relative => !string.Equals(relative, SetupLayout.ManifestFile, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
        foreach (string relative in present.Where(relative => !expected.ContainsKey(relative)))
        {
            problems.Add($"{relative} is in the payload but not in its manifest");
        }

        foreach ((string relative, string hash) in expected.OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            string file = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file))
            {
                problems.Add($"{relative} is in the manifest but missing from the payload");
            }
            else if (!string.Equals(Hash(file), hash, StringComparison.Ordinal))
            {
                problems.Add($"{relative} does not match its manifest (SHA-256 differs)");
            }
        }

        return (problems.Count == 0 ? present : [], problems);
    }

    /// <summary>The SHA-256 of <paramref name="file"/>, lower-case hex.</summary>
    public static string Hash(string file)
    {
        using FileStream stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static Dictionary<string, string> Read(byte[] json)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("it is not one JSON object");
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty entry in document.RootElement.EnumerateObject())
        {
            string relative = entry.Name.Replace('\\', '/');
            bool safe = relative.Length > 0
                && !Path.IsPathRooted(relative)
                && relative.Split('/').All(static part => part.Length > 0 && part is not ("." or ".."));
            if (!safe || entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigitLower))
            {
                throw new FormatException($"the entry '{entry.Name}' is not a relative path with a lower-case SHA-256");
            }

            if (files.Count == MaxFiles || !files.TryAdd(relative, hash))
            {
                throw new FormatException($"the entry '{entry.Name}' is one too many or named twice");
            }
        }

        return files;
    }
}
