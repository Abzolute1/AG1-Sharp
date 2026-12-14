using System.Text.Json;
using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>
/// What AG1's installation says its bundled skills hold (skills of 2026-12-10): its <c>manifest.json</c>, which the packaging gate writes
/// and <c>ag1s setup install</c> verifies, names every file of <c>skills\&lt;name&gt;\</c> by its SHA-256. A bundled skill is served
/// without the owner's separate approval only while its folder is exactly that: the same files, each with the same bytes.
/// </summary>
internal static class BundledManifest
{
    /// <summary>The manifest's name, beside the executables.</summary>
    public const string File = "manifest.json";

    /// <summary>
    /// Why the bundled skill in <paramref name="folder"/>, below <paramref name="bundledRoot"/>, is not as AG1 shipped it, with the files that
    /// differ; null when it is.
    /// </summary>
    public static (string? Problem, IReadOnlyList<string> Changed) Check(string bundledRoot, SkillFolder folder)
    {
        ArgumentNullException.ThrowIfNull(bundledRoot);
        ArgumentNullException.ThrowIfNull(folder);
        string manifest = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(bundledRoot))!, File);
        Dictionary<string, string> shipped;
        try
        {
            shipped = Read(manifest);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or JsonException)
        {
            return ("AG1's installation has no manifest.json that names its files, so its bundled skills cannot be checked; reinstall AG1", []);
        }

        string prefix = Path.GetFileName(Path.TrimEndingDirectorySeparator(bundledRoot)) + "/" + folder.FolderName + "/";
        List<SkillFile> recorded = [.. shipped.Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(entry => new SkillFile(entry.Key[prefix.Length..], "sha256:" + entry.Value, 0))];
        IReadOnlyList<string> changed = SkillDigest.Changed(recorded, folder.Files);
        return changed.Count == 0
            ? (null, [])
            : ($"its folder is not as AG1 shipped it ({string.Join(", ", changed.Take(5))}{(changed.Count > 5 ? ", ..." : string.Empty)}); reinstall AG1 to have it again", changed);
    }

    private static Dictionary<string, string> Read(string manifest)
    {
        using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllBytes(manifest));
        return document.RootElement.ValueKind == JsonValueKind.Object
            ? document.RootElement.EnumerateObject().Where(static entry => entry.Value.ValueKind == JsonValueKind.String).ToDictionary(static entry => entry.Name, static entry => entry.Value.GetString()!, StringComparer.Ordinal)
            : throw new JsonException("the manifest is not an object");
    }
}
