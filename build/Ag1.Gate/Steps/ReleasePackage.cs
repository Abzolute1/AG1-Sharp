using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Ports;

namespace Ag1.Gate.Steps;

/// <summary>
/// The release artifact of P8.4 contract 6 (plan revision 126, design notes H6): the payload put together
/// from the published installation and the desktop's Release output, one file per path, its <c>manifest.json</c> of relative path
/// → lower-case SHA-256 (the form <c>ag1s setup install</c> verifies), and the zip of both.
/// </summary>
internal static class ReleasePackage
{
    /// <summary>The manifest's name, beside the executables.</summary>
    public const string ManifestFile = "manifest.json";

    /// <summary>
    /// What every payload must hold, by relative path with forward slashes: the executables, the two that run inside containers,
    /// and the app's icon, which the desktop's window loads from beside it.
    /// </summary>
    public static IReadOnlyList<string> RequiredFiles { get; } =
    [
        "ag1s.exe",
        "ag1s-host.exe",
        "ag1s-desktop.exe",
        "ag1s-setup.exe",
        "contained/ag1s-toolhost.exe",
        "contained/ag1s-probe.exe",
        "Assets/AppIcon.ico",
    ];

    /// <summary>The <see cref="RequiredFiles"/> that <paramref name="payload"/> lacks.</summary>
    public static IReadOnlyList<string> Missing(string payload) =>
        [.. RequiredFiles.Where(relative => !File.Exists(Path.Combine(payload, relative.Replace('/', Path.DirectorySeparatorChar))))];

    /// <summary>
    /// Copies every file of <paramref name="sources"/> into <paramref name="payload"/>, keeping each relative path; a path two
    /// sources give with different bytes is a conflict, and the package is not made.
    /// </summary>
    /// <returns>The conflicts, empty when the payload is complete.</returns>
    public static IReadOnlyList<string> Assemble(IReadOnlyList<string> sources, string payload, IIdSource ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        string staging = Sibling(payload, "staging", ids);
        try
        {
            Directory.CreateDirectory(staging);
            var conflicts = new List<string>();
            foreach (string source in sources)
            {
                foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
                {
                    string relative = Path.GetRelativePath(source, file);
                    if (string.Equals(relative, ManifestFile, StringComparison.OrdinalIgnoreCase) || IsBuildOnly(file))
                    {
                        continue;
                    }

                    string target = Path.Combine(staging, relative);
                    if (File.Exists(target))
                    {
                        if (!string.Equals(Hash(target), Hash(file), StringComparison.Ordinal))
                        {
                            conflicts.Add(relative.Replace('\\', '/') + " differs between the sources");
                        }

                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                }
            }

            if (conflicts.Count > 0)
            {
                return conflicts;
            }

            Replace(payload, staging, ids);
            return conflicts;
        }
        finally
        {
            DeleteIfPresent(staging);
        }
    }

    /// <summary>
    /// Promotes a fully assembled sibling directory. A process using the current payload can prevent its directory from moving on
    /// Windows; in that case the current payload stays untouched rather than being partly deleted.
    /// </summary>
    private static void Replace(string payload, string staging, IIdSource ids)
    {
        if (!Directory.Exists(payload))
        {
            Directory.Move(staging, payload);
            return;
        }

        string previous = Sibling(payload, "previous", ids);
        try
        {
            Directory.Move(payload, previous);
        }
        catch (IOException exception)
        {
            throw new IOException($"Cannot replace the active payload at {payload}. Close any AG1-dev process using it and retry.", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new UnauthorizedAccessException($"Cannot replace the active payload at {payload}. Close any AG1-dev process using it and retry.", exception);
        }

        try
        {
            Directory.Move(staging, payload);
        }
        catch
        {
            try
            {
                Directory.Move(previous, payload);
            }
            catch (Exception restoreFailure) when (restoreFailure is IOException or UnauthorizedAccessException)
            {
                // Preserve the original replacement failure; the moved-aside payload is still available for manual recovery.
            }

            throw;
        }

        DeleteIfPresent(previous);
    }

    private static void DeleteIfPresent(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception cleanupFailure) when (cleanupFailure is IOException or UnauthorizedAccessException)
        {
            // A failed cleanup must not turn a complete replacement into a failed package. The retained prior directory remains available for recovery.
        }
    }

    private static string Sibling(string payload, string purpose, IIdSource ids) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{payload}.{purpose}-{ids.Next():x}");

    /// <summary>
    /// Whether <paramref name="file"/> is for building and debugging, not for running: debug symbols (<c>.pdb</c>), and the API
    /// documentation <c>.xml</c> beside an assembly of the same name. Two builds give such files other bytes for the same path.
    /// </summary>
    public static bool IsBuildOnly(string file)
    {
        string extension = Path.GetExtension(file);
        if (string.Equals(extension, ".pdb", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string stem = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
        return string.Equals(extension, ".xml", StringComparison.OrdinalIgnoreCase) && (File.Exists(stem + ".dll") || File.Exists(stem + ".exe"));
    }

    /// <summary>Writes <paramref name="payload"/>'s manifest: every file but the manifest, by relative path with forward slashes, sorted.</summary>
    public static void WriteManifest(string payload)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            foreach (string file in Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(payload, file).Replace('\\', '/'))
                .Where(static relative => !string.Equals(relative, ManifestFile, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal))
            {
                writer.WriteString(file, Hash(Path.Combine(payload, file)));
            }

            writer.WriteEndObject();
        }

        File.WriteAllText(Path.Combine(payload, ManifestFile), Encoding.UTF8.GetString(buffer.ToArray()) + "\n");
    }

    /// <summary>Zips <paramref name="payload"/> into <paramref name="zip"/>, replacing any there was.</summary>
    public static void Zip(string payload, string zip)
    {
        if (File.Exists(zip))
        {
            File.Delete(zip);
        }

        ZipFile.CreateFromDirectory(payload, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
    }

    /// <summary>The SHA-256 of <paramref name="file"/>, lower-case hex.</summary>
    public static string Hash(string file)
    {
        using FileStream stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
