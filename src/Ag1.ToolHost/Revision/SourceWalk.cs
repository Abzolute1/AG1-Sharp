using System.Globalization;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;

namespace Ag1.ToolHost.Revision;

/// <summary>
/// The files a source revision or a manifest counts (P4.4 contract 9; plan revision 39, V1 to V3): every file not
/// ignored, reparse points neither entered nor counted, sorted by the UTF-8 bytes of the path. The walk never leaves
/// anything out without saying so: past the limits, or at a directory it cannot list, is deeper than 32 levels or holds
/// more than 10,000 entries, it refuses with <c>SourceTooLargeToCertify</c>.
/// </summary>
internal static class SourceWalk
{
    /// <summary>The files the walk counts, sorted by the UTF-8 bytes of their paths.</summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="rules">What is left out.</param>
    /// <param name="limits">The limits past which the walk refuses.</param>
    /// <param name="content">Whether the files will be read, so that the byte limit applies.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <param name="anchors">
    /// When given, receives one line for each directory entered where a default of <see cref="IgnoreRules"/> applies:
    /// its path (empty for the root), a NUL, and the names left out there, lower-cased, sorted and joined by commas.
    /// </param>
    public static IReadOnlyList<WalkedSource> Files(WorkspaceHandle workspace, IgnoreRules rules, SourceLimits limits, bool content, CancellationToken cancellationToken, List<string>? anchors = null)
    {
        var files = new List<WalkedSource>();
        long bytes = 0;
        using (WorkspaceDirectory root = workspace.OpenWalk())
        {
            Walk(root, new Walking(rules, limits, content, files, anchors), 1, ref bytes, cancellationToken);
        }

        // Each path's UTF-8 bytes are computed once, not at every comparison.
        byte[][] keys = [.. files.Select(static file => Encoding.UTF8.GetBytes(file.Path))];
        WalkedSource[] sorted = [.. files];
        Array.Sort(keys, sorted, Utf8Bytes.Order);
        return sorted;
    }

    /// <summary>
    /// Walks a directory held open, listing it through its handle and opening each subdirectory relative to it, so each
    /// component is judged once (plan revision 59, M3a).
    /// </summary>
    private static void Walk(WorkspaceDirectory directory, Walking walking, int depth, ref long bytes, CancellationToken cancellationToken)
    {
        (IgnoreRules rules, SourceLimits limits, bool content, List<WalkedSource> files, List<string>? anchors) = walking;
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<WorkspaceEntry> entries;
        try
        {
            entries = directory.List();
        }
        catch (WorkspacePathException unlisted) when (directory.Path is not null || unlisted.Code == ErrorCodes.PathLimitExceeded)
        {
            // A directory too large to list is refused as one that cannot be listed, the root among them.
            throw Refused($"the directory {directory.Path ?? "."} cannot be listed ({unlisted.Code}: {unlisted.Message})");
        }

        // The defaults that apply among this directory's children, from its own files (audit G1).
        IReadOnlySet<string> defaults = IgnoreRules.DefaultsAt(directory.Path is null, entries);
        if (anchors is not null && defaults.Count > 0)
        {
            anchors.Add((directory.Path ?? string.Empty) + "\0" + string.Join(',', defaults.Select(static name => name.ToLowerInvariant()).Order(StringComparer.Ordinal)));
        }

        foreach (WorkspaceEntry entry in entries)
        {
            string path = directory.Path is null ? entry.Name : directory.Path + "/" + entry.Name;
            if (entry.IsReparsePoint)
            {
                continue;
            }

            if (entry.IsDirectory)
            {
                if (rules.IgnoresDirectory(path, entry.Name, defaults))
                {
                    continue;
                }

                if (depth >= WorkspaceHandle.MaxRecursionDepth)
                {
                    throw Refused($"the directory {path} is deeper than {WorkspaceHandle.MaxRecursionDepth} levels");
                }

                WorkspaceDirectory child;
                try
                {
                    child = directory.OpenDirectory(entry.Name);
                }
                catch (WorkspacePathException unopened)
                {
                    throw Refused($"the directory {path} cannot be listed ({unopened.Code}: {unopened.Message})");
                }

                using (child)
                {
                    Walk(child, walking, depth + 1, ref bytes, cancellationToken);
                }

                continue;
            }

            if (rules.IgnoresFile(path, entry.Name))
            {
                continue;
            }

            files.Add(new WalkedSource(path, entry, directory.VolumeSerial));
            bytes += entry.Length;
            if (files.Count > limits.Files)
            {
                throw Refused(string.Create(CultureInfo.InvariantCulture, $"it holds more than {limits.Files} files that are not ignored"));
            }

            if (content && bytes > limits.Bytes)
            {
                throw Refused(string.Create(CultureInfo.InvariantCulture, $"its files that are not ignored hold more than {limits.Bytes} bytes"));
            }
        }
    }

    private static ToolException Refused(string why) =>
        new(ErrorCodes.SourceTooLargeToCertify, $"The workspace's revision cannot be certified: {why}. Ignore what need not count in .ag1s/ignore.");

    /// <summary>What one walk works with and collects.</summary>
    private sealed record Walking(IgnoreRules Rules, SourceLimits Limits, bool Content, List<WalkedSource> Files, List<string>? Anchors);

    /// <summary>The order of UTF-8 byte strings, byte by byte.</summary>
    private sealed class Utf8Bytes : IComparer<byte[]>
    {
        public static readonly Utf8Bytes Order = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
