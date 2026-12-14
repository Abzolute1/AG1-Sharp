using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The tool host's <c>digest</c> over some files, run as one operation in tier T1: each path's SHA-256 through the workspace handle,
/// contained and read-only. What a task state's <c>file:</c> references, the tail's freshness, the episodes' health and a plan's named
/// files are checked by.
/// </summary>
internal static class FileDigests
{
    /// <summary>Each path's digest, null for a path with no file; null when the run did not succeed.</summary>
    public static async Task<IReadOnlyDictionary<string, string?>?> RunAsync(ExecutionScope scope, OperationExecutor executor, string kind, string callId, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var request = new OperationRequest(
            kind,
            KernelTools.DigestEntry,
            callId,
            Arguments(paths),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            KernelTools.DigestEntry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Target: null,
            Describe: static () => []);
        OperationRecord dryRun = await executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (dryRun is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return null;
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        if (!receipt.Data.TryGetProperty("files", out JsonElement found) || found.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var hashes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (JsonElement file in found.EnumerateArray())
        {
            if (file.TryGetProperty("path", out JsonElement path) && path.GetString() is { } name)
            {
                hashes[name] = file.TryGetProperty("sha256", out JsonElement sha) && sha.ValueKind == JsonValueKind.String ? sha.GetString() : null;
            }
        }

        return hashes;
    }

    private static byte[] Arguments(IEnumerable<string> paths)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("paths");
            // Each path is hashed once, however often it is cited.
            foreach (string path in paths.Distinct(StringComparer.Ordinal))
            {
                writer.WriteStringValue(path);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }
}
