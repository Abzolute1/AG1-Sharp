using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Revision;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// The source revision of the workspace (design spec P4.4 contract 9; plan revision 39, V1 to V4): SHA-256 over one
/// line per file that is not ignored, sorted by the UTF-8 bytes of the path. <c>content</c>:
/// <c>&lt;path&gt; 0x00 &lt;sha256&gt; 0x0A</c>, every file read whole; <c>stat</c>:
/// <c>&lt;path&gt; 0x00 &lt;size&gt; 0x00 &lt;last-write ticks&gt; 0x00 &lt;volume serial&gt;:&lt;file id&gt; 0x0A</c>,
/// nothing read. Computed in T1 with no metadata cache; refused past the limits or where the walk would leave a file out.
/// </summary>
internal static class RevisionCalculator
{
    /// <summary>Told how many files, and bytes, have been read whole so far.</summary>
    internal delegate ValueTask ReadProgress(long files, long bytes);

    public static Task<WorkspaceRevision> ComputeAsync(WorkspaceHandle workspace, WorkspaceRevisionMode mode, CancellationToken cancellationToken, ReadProgress? progress = null) =>
        ComputeAsync(workspace, mode, SourceLimits.Contract, cancellationToken, progress);

    /// <summary>
    /// The revision under <paramref name="limits"/>; tests give smaller ones. <paramref name="progress"/> is told, after each file read
    /// whole, how many files and bytes have been read (2026-12-11), for the Host's wait.
    /// </summary>
    public static async Task<WorkspaceRevision> ComputeAsync(WorkspaceHandle workspace, WorkspaceRevisionMode mode, SourceLimits limits, CancellationToken cancellationToken, ReadProgress? progress = null)
    {
        IgnoreRules rules = await IgnoreRules.ReadAsync(workspace, cancellationToken).ConfigureAwait(false);
        bool content = mode == WorkspaceRevisionMode.Content;
        IReadOnlyList<WalkedSource> files = SourceWalk.Files(workspace, rules, limits, content, cancellationToken);
        IReadOnlyDictionary<string, Sha256Digest>? digests = content ? await DigestsAsync(workspace, files, progress, cancellationToken).ConfigureAwait(false) : null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long bytes = 0;
        foreach (WalkedSource file in files)
        {
            string state = digests is not null ? ExpectedDigest.Hex(digests[file.Path]) : Stat(file);
            hash.AppendData(Encoding.UTF8.GetBytes(file.Path + "\0" + state + "\n"));
            bytes += file.Entry.Length;
        }

        return new WorkspaceRevision(new Sha256Digest(hash.GetHashAndReset()), files.Count, bytes);
    }

    /// <summary>A file's digest, read whole through the workspace handle.</summary>
    public static async Task<Sha256Digest> DigestAsync(WorkspaceHandle workspace, string path, CancellationToken cancellationToken)
    {
        FileStream file = workspace.OpenRead(path);
        await using (file.ConfigureAwait(false))
        {
            return new Sha256Digest(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>
    /// Every walked file's digest (plan revision 59, M3c): each directory that holds one is opened and judged once, and
    /// its files are opened relative to it, each judged and read whole.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, Sha256Digest>> DigestsAsync(WorkspaceHandle workspace, IReadOnlyList<WalkedSource> files, ReadProgress? progress, CancellationToken cancellationToken)
    {
        var digests = new Dictionary<string, Sha256Digest>(files.Count, StringComparer.Ordinal);
        long bytes = 0;
        foreach (IGrouping<string?, WalkedSource> folder in files.GroupBy(static file => DirectoryOf(file.Path), StringComparer.Ordinal))
        {
            using WorkspaceDirectory directory = workspace.OpenWalk(folder.Key);
            foreach (WalkedSource file in folder)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileStream stream = directory.OpenRead(file.Entry.Name);
                await using (stream.ConfigureAwait(false))
                {
                    digests[file.Path] = new Sha256Digest(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
                }

                bytes += file.Entry.Length;
                if (progress is not null)
                {
                    await progress(digests.Count, bytes).ConfigureAwait(false);
                }
            }
        }

        return digests;
    }

    private static string? DirectoryOf(string path) => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : null;

    /// <summary>A file's <c>stat</c> line from its listing alone (M3b): no file is opened.</summary>
    private static string Stat(WalkedSource file) =>
        string.Create(CultureInfo.InvariantCulture, $"{file.Entry.Length}\0{file.Entry.LastWriteTime}\0{file.VolumeSerial:x16}:{file.Entry.FileId:x32}");
}
