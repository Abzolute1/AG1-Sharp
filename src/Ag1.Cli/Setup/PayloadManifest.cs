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
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> Problems, string ManifestHash) Verify(string directory)
    {
        string manifestPath = Path.Combine(directory, SetupLayout.ManifestFile);
        if (!File.Exists(manifestPath))
        {
            return ([], [$"{SetupLayout.ManifestFile} is missing from {directory}"], string.Empty);
        }

        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint ||
            (File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
        {
            return ([], ["The release directory and its manifest must not be links."], string.Empty);
        }

        string digest;
        Dictionary<string, string> expected;
        try
        {
            byte[] manifest = File.ReadAllBytes(manifestPath);
            expected = Read(manifest);
            digest = Convert.ToHexStringLower(SHA256.HashData(manifest));
        }
        catch (JsonException error)
        {
            return ([], [$"{SetupLayout.ManifestFile} is not a manifest: {error.Message}"], string.Empty);
        }
        catch (FormatException error)
        {
            return ([], [$"{SetupLayout.ManifestFile} is not a manifest: {error.Message}"], string.Empty);
        }

        var problems = new List<string>();
        // Inspect each directory before descending. Never follow a link supplied by the package.
        var present = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(directory));
        while (pending.TryPop(out DirectoryInfo? folder))
        {
            foreach (FileSystemInfo item in folder.EnumerateFileSystemInfos())
            {
                string relative = Path.GetRelativePath(directory, item.FullName).Replace('\\', '/');
                if ((item.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                {
                    return ([], [$"{relative} is a link in the release"], digest);
                }

                if (item is DirectoryInfo child)
                {
                    pending.Push(child);
                }
                else if (!string.Equals(relative, SetupLayout.ManifestFile, StringComparison.OrdinalIgnoreCase))
                {
                    if (!expected.ContainsKey(relative) || !present.TryAdd(relative, item.FullName))
                    {
                        return ([], [$"{relative} is extra or repeated in the payload"], digest);
                    }
                }
            }
        }

        foreach ((string relative, string hash) in expected.OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!present.TryGetValue(relative, out string? file))
            {
                problems.Add($"{relative} is in the manifest but missing from the payload");
            }
            else if (!string.Equals(Hash(file), hash, StringComparison.Ordinal))
            {
                problems.Add($"{relative} does not match its manifest (SHA-256 differs)");
            }
        }

        return (problems.Count == 0 ? [.. present.Keys.Order(StringComparer.OrdinalIgnoreCase)] : [], problems, digest);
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
                && !string.Equals(relative, SetupLayout.ManifestFile, StringComparison.OrdinalIgnoreCase)
                && !relative.Contains(':', StringComparison.Ordinal)
                && relative.Split('/').All(static part => part.Length > 0 && part[^1] is not ('.' or ' '));
            if (!safe || entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigitLower))
            {
                throw new FormatException($"the entry '{entry.Name}' is not a relative path with a lower-case SHA-256");
            }

            if (files.Count == MaxFiles || !files.TryAdd(relative, hash))
            {
                throw new FormatException($"the entry '{entry.Name}' is one too many or named twice");
            }
        }

        if (files.Count == 0)
        {
            throw new FormatException("the manifest lists no files");
        }

        return files;
    }
}
