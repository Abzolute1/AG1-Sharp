using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Finds out what an interrupted file change did (design spec §7.4, effect resolution). The operation
/// recorded, before it started, the digest of the file as it was and the digest the change intended. The file
/// is read again in the read-only tier: if it is as it was, the change was not applied; if it is as intended,
/// it was; anything else stays unknown. Nothing is run again.
/// </summary>
internal sealed class EffectResolver
{
    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public EffectResolver(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    /// <summary>Whether an operation ended without its effect being known, in a way that reading its target can settle.</summary>
    public static bool CanResolve(OperationRecord operation) =>
        operation is { State: OperationState.Interrupted or OperationState.Cancelled, Effect: EffectCertainty.Unknown, HasTargetEvidence: true, EffectResolved: false };

    /// <summary>
    /// Reads the target's state with the dry run of the same change, which reports the file's digest whatever
    /// else it finds, and records the effect when the digest decides it.
    /// </summary>
    public async Task ResolveAsync(OperationRecord operation, ToolCatalogEntry entry, ReadOnlyMemory<byte> probeArguments)
    {
        var probe = new OperationRequest(
            entry.Name + ".resolve",
            entry,
            "resolve:" + operation.Id,
            probeArguments,
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            entry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Target: null,
            Describe: static () => []);
        OperationRecord looked = await _executor.RunAsync(probe, CancellationToken.None).ConfigureAwait(false);
        if (looked.ResultDigest is not { } digest)
        {
            return;
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, CancellationToken.None).ConfigureAwait(false);
        if (receipt.Target is not { } found)
        {
            return;
        }

        // A file that does not exist is recorded as the all-zero digest, as it was when the operation started.
        Sha256Digest now = found.Before ?? Sha256Digest.Zero;
        EffectCertainty? effect = now == operation.TargetIntended ? EffectCertainty.Committed
            : now == operation.TargetBefore ? EffectCertainty.None
            : null;
        if (effect is { } known)
        {
            await _scope.Journal.AppendAsync(new OpEffectResolved(operation.Id, known, found.Before)).ConfigureAwait(false);
        }
    }
}
