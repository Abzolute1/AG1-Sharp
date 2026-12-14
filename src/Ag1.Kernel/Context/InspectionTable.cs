using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Context;

/// <summary>
/// The tail's <c>&lt;inspection&gt;</c> (§7.12.1 region 3; P4.4 contract 7; plan revision 38, R9): the files read so far
/// in the session, each <c>read</c> result's file and each capsule excerpt's, the latest 32 distinct paths, newest
/// first; each with whether it is, now, as it was read. The files are read from the stored receipts, which never change.
/// </summary>
internal sealed class InspectionTable
{
    /// <summary>The most files the table shows.</summary>
    public const int Rows = 32;

    private const string Read = "read";
    private const string SourceContext = "source_context";

    private readonly Dictionary<Sha256Digest, IReadOnlyList<(string Path, string Sha256)>> _known = [];

    /// <summary>The files read so far, newest first, each path once with the digest it was last read at.</summary>
    public async Task<IReadOnlyList<(string Path, string Sha256)>> FilesAsync(KernelPorts ports, SessionRecord record, CancellationToken cancellationToken)
    {
        var files = new List<(string Path, string Sha256)>(Rows);
        foreach (OperationRecord operation in record.NewestOperations)
        {
            if (operation is not { State: OperationState.Succeeded, ResultDigest: { } digest } || operation.Kind is not (Read or SourceContext))
            {
                continue;
            }

            if (!_known.TryGetValue(digest, out IReadOnlyList<(string Path, string Sha256)>? read))
            {
                read = Files(operation.Kind, await ReceiptStore.LoadAsync(ports.Blobs, digest, cancellationToken).ConfigureAwait(false));
                _known[digest] = read;
            }

            foreach ((string path, string sha256) in read.Where(file => !files.Exists(known => string.Equals(known.Path, file.Path, StringComparison.Ordinal))))
            {
                if (files.Count == Rows)
                {
                    return files;
                }

                files.Add((path, sha256));
            }
        }

        return files;
    }

    /// <summary>One line per file: its path, whether it is current, stale, missing or unchecked, and the digest it was read at.</summary>
    public static IReadOnlyList<string> Lines(IReadOnlyList<(string Path, string Sha256)> files, IReadOnlyDictionary<string, string?>? found) =>
        [.. files.Select(file => $"{TailProjections.OneLine(file.Path)} {Status(file, found)} (as read: sha256:{file.Sha256[..Math.Min(12, file.Sha256.Length)]})")];

    /// <summary>A file's status: <c>unchecked</c> when the check did not run or did not answer for it.</summary>
    public static string Status((string Path, string Sha256) file, IReadOnlyDictionary<string, string?>? found) =>
        found is null || !found.TryGetValue(file.Path, out string? now) ? "unchecked"
        : now is null ? "missing"
        : string.Equals(now, file.Sha256, StringComparison.Ordinal) ? "current"
        : "stale";

    private static IReadOnlyList<(string Path, string Sha256)> Files(string kind, ToolReceipt receipt)
    {
        JsonElement data = receipt.Data;
        if (data.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        if (string.Equals(kind, Read, StringComparison.Ordinal))
        {
            return data.TryGetProperty("path", out JsonElement path) && data.TryGetProperty("sha256", out JsonElement sha) && path.GetString() is { } p && sha.GetString() is { } h
                ? [(p, h)]
                : [];
        }

        return data.TryGetProperty("excerpts", out JsonElement excerpts) && excerpts.ValueKind == JsonValueKind.Array
            ? [.. excerpts.EnumerateArray()
                .Select(static excerpt => excerpt.TryGetProperty("file", out JsonElement file) && file.ValueKind == JsonValueKind.String ? KernelTools.FileReference(file.GetString()!) : null)
                .OfType<(string Path, string Sha256)>()]
            : [];
    }
}
