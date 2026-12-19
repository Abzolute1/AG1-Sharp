using System.IO.Compression;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels.Backends;
using Ag1.Host.LocalModels.Downloads;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// Completes a llama.cpp download: its verified archives are unpacked into a new folder under <c>local\backends</c> (never over an
/// existing backend: a name in use gets a number), every entry checked to stay inside it and the whole kept under
/// <see cref="MaxUnpacked"/>; the folder is marked with what it holds and becomes a backend. It is made the default unless the default
/// is a build the owner added himself, whose tuning always wins. The archives are then deleted; every earlier backend is kept.
/// </summary>
internal sealed class LlamaFinisher(BackendStore backends) : IDownloadFinisher
{
    /// <summary>The kind of download it completes.</summary>
    public const string Kind = "llamacpp";

    /// <summary>The most an unpacked build may take.</summary>
    public const long MaxUnpacked = 8L << 30;

    private const int MaxEntries = 20_000;

    /// <inheritdoc />
    public Task<DownloadOutcome> FinishAsync(DownloadRecord record, Action<string> stage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(stage);
        stage(DownloadStages.Unpacking);
        return Task.Run(() => UnpackOrClean(record, cancellationToken), cancellationToken);
    }

    /// <summary>Only the temporary folder created by this attempt is ever cleaned up.</summary>
    private DownloadOutcome UnpackOrClean(DownloadRecord record, CancellationToken cancellationToken)
    {
        string temporary = Path.Combine(backends.Root, ".unpacking-" + Path.GetRandomFileName());
        Directory.CreateDirectory(temporary);
        try
        {
            return Unpack(record, temporary, cancellationToken);
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporary))
                {
                    Directory.Delete(temporary, recursive: true);
                }
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // A cleanup failure cannot undo an installation or hide its original failure.
            }
        }
    }

    private DownloadOutcome Unpack(DownloadRecord record, string temporary, CancellationToken cancellationToken)
    {
        string tag = record.Details["tag"];
        string flavour = record.Details["flavour"];
        long unpacked = 0;
        foreach (DownloadFile file in record.Files)
        {
            unpacked = Extract(file.Destination, temporary, unpacked, cancellationToken);
        }

        string server = ServerFolder(temporary) ?? throw new DownloadFailure($"The download of llama.cpp {tag} held no {BackendFolders.ServerName}; nothing was kept.", resumable: false);
        File.WriteAllBytes(Path.Combine(server, BackendFolders.MarkerName), JsonSerializer.SerializeToUtf8Bytes(new BackendMarker(1, tag, flavour, [.. record.Files.Select(static file => file.Name)]), LocalJsonContext.Default.BackendMarker));
        string final = Unused(Path.Combine(backends.Root, $"llama.cpp-{tag}-{Slug(flavour)}"));
        (IReadOnlyList<BackendEntry> existing, string? defaultId) = backends.List();
        bool makeDefault = existing.FirstOrDefault(backend => string.Equals(backend.Id, defaultId, StringComparison.Ordinal)) is not { Owned: false };
        BackendEntry added;
        cancellationToken.ThrowIfCancellationRequested();
        Directory.Move(server, final);
        try
        {
            added = backends.Add(final, record.Details.GetValueOrDefault("name"), record.Details.GetValueOrDefault("description"), owned: true, makeDefault).Backend;
        }
        catch
        {
            // Registration is the commit point. Put this attempt back in its own temporary
            // folder for cleanup. The verified downloads stay in place for a retry.
            Directory.Move(final, server);
            throw;
        }

        RemoveArchives(record);
        return new DownloadOutcome(added.Id, makeDefault ? $"{added.Name} is ready and is the default backend." : $"{added.Name} is ready; your own build stays the default.");
    }

    private static void RemoveArchives(DownloadRecord record)
    {
        try
        {
            foreach (DownloadFile file in record.Files.Where(static file => file.CreatedByDownload == true))
            {
                File.Delete(file.Destination);
            }

            string? staging = Path.GetDirectoryName(record.Files[0].Destination);
            if (staging is not null && Directory.Exists(staging) && !Directory.EnumerateFileSystemEntries(staging).Any())
            {
                Directory.Delete(staging);
            }
        }
        catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
        {
            // The backend is already registered. A leftover archive is not a failed installation.
        }
    }

    /// <summary>
    /// Unpacks <paramref name="archive"/> into <paramref name="folder"/>; the bytes unpacked so far, every archive counted. Every entry is
    /// looked at first (its name stays inside the folder, the count and the size stay bounded) and nothing is written before; the
    /// unpacking itself is the runtime's, which refuses an entry outside the folder too.
    /// </summary>
    private static long Extract(string archive, string folder, long unpacked, CancellationToken cancellationToken)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        using (ZipArchive zip = ZipFile.OpenRead(archive))
        {
            if (zip.Entries.Count > MaxEntries)
            {
                throw new DownloadFailure($"{Path.GetFileName(archive)} holds more files than a llama.cpp build does; nothing was kept.", resumable: false);
            }

            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string[] segments = entry.FullName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
                bool inside = segments.Length > 0 && !segments.Any(static segment => segment is "." or ".." || segment.Contains(':', StringComparison.Ordinal))
                    && Path.GetFullPath(Path.Combine(folder, entry.FullName)).StartsWith(root, StringComparison.OrdinalIgnoreCase);
                if (!inside)
                {
                    throw new DownloadFailure($"{Path.GetFileName(archive)} has a file that would land outside its folder ({entry.FullName}); nothing was kept.", resumable: false);
                }

                unpacked += entry.Length;
                if (unpacked > MaxUnpacked)
                {
                    throw new DownloadFailure($"{Path.GetFileName(archive)} unpacks to more than a llama.cpp build takes; nothing was kept.", resumable: false);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        ZipFile.ExtractToDirectory(archive, folder, overwriteFiles: true);
        return unpacked;
    }
    /// <summary>The folder that holds the server: the top, or its one subfolder when the archive wraps the build in one.</summary>
    private static string? ServerFolder(string folder)
    {
        if (File.Exists(Path.Combine(folder, BackendFolders.ServerName)))
        {
            return folder;
        }

        string[] inner = Directory.GetDirectories(folder);
        return inner.Length == 1 && File.Exists(Path.Combine(inner[0], BackendFolders.ServerName)) ? inner[0] : null;
    }

    private static string Unused(string folder)
    {
        string candidate = folder;
        for (int number = 2; Directory.Exists(candidate) || File.Exists(candidate); number++)
        {
            candidate = folder + "-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    private static string Slug(string flavour) => new([.. flavour.ToLowerInvariant().Select(static character => char.IsAsciiLetterOrDigit(character) ? character : '-')]);
}
