using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Records the egress requests of one operation on its session's stream (design spec §7.6, "What is
/// journaled"). Several requests of the operation may be under way at once, so the appends are made one after
/// another, and the numbers are given in that order without a gap. Nothing else appends to the session's
/// stream while the operation's gate is open: the executor waits for the tool's call, and closes the gate before
/// it records the outcome.
/// </summary>
internal sealed class EgressLedger : IEgressLedger, IDisposable
{
    /// <summary>The source class of content that came from the network through the Host (§7.9).</summary>
    public const string WebSourcePrefix = "web:";

    private readonly SessionJournal _journal;
    private readonly OperationId _operation;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private int _lastSeq;

    public EgressLedger(SessionJournal journal, OperationId operation)
    {
        _journal = journal;
        _operation = operation;
    }

    /// <inheritdoc />
    public async ValueTask<int> RequestedAsync(string method, string origin, Sha256Digest urlSha256, long bodyBytes, Sha256Digest? bodySha256)
    {
        await _writing.WaitAsync().ConfigureAwait(false);
        try
        {
            // The number is taken only once the journal has accepted it, so a refused append leaves no gap.
            int seq = _lastSeq + 1;
            await _journal.AppendAsync(new EgressRequested(_operation, seq, method, origin, urlSha256, bodyBytes, bodySha256)).ConfigureAwait(false);
            _lastSeq = seq;
            return seq;
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask DeniedAsync(int requestSeq, string reason, string? address) =>
        WriteAsync(new EgressDenied(_operation, requestSeq, reason, address));

    /// <inheritdoc />
    public ValueTask CompletedAsync(int requestSeq, string origin, int status, string remoteAddress, Sha256Digest responseSha256, long responseBytes, bool truncated) =>
        WriteAsync(
            new EgressCompleted(_operation, requestSeq, status, remoteAddress, responseSha256, responseBytes, truncated),
            new SessionTainted(WebSourcePrefix + origin, _operation));

    /// <inheritdoc />
    public ValueTask FailedAsync(int requestSeq, string errorCode) =>
        WriteAsync(new EgressFailed(_operation, requestSeq, errorCode));

    /// <summary>Releases the lock that orders the appends. Called once the operation's gate is closed.</summary>
    public void Dispose() => _writing.Dispose();

    private async ValueTask WriteAsync(params EventPayload[] payloads)
    {
        await _writing.WaitAsync().ConfigureAwait(false);
        try
        {
            await _journal.AppendAsync(payloads).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }
    }
}
