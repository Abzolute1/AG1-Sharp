using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;

namespace Ag1.Journal;

/// <summary>
/// Records grants and contained launches on the stream of their workspace (journal schema 2) and answers which
/// grants are in force. Appends from one instance are serialised, so the Host's single instance never conflicts
/// with itself. A version conflict means another appender of the same stream committed first; the append is
/// then repeated against the new version. Each such conflict is progress by someone else, so the loop ends; the
/// ceiling only stops a defect from spinning forever.
/// </summary>
public sealed class ContainmentJournal : IContainmentJournal, IAsyncDisposable
{
    private const int MaxAttempts = 64;

    private readonly IJournalWriter _writer;
    private readonly JournalReader _reader;
    private readonly IIdSource _ids;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Creates the adapter.</summary>
    /// <param name="writer">The journal's single writer.</param>
    /// <param name="reader">
    /// The reader of the process that holds the writer, <see cref="JournalWriter.Reader"/>, whose queries run on the
    /// journal task (design spec CO-6, revision 11). The adapter does not close it.
    /// </param>
    /// <param name="ids">The source of event ids.</param>
    public ContainmentJournal(IJournalWriter writer, JournalReader reader, IIdSource ids)
    {
        _writer = writer;
        _reader = reader;
        _ids = ids;
    }

    /// <inheritdoc />
    public async ValueTask WorkspaceGrantedAsync(WorkspaceGrant grant, IReadOnlyList<string> traverseFolders, int hardLinkedFiles, ControlConsumption? consumption, CancellationToken cancellationToken)
    {
        WorkspaceGranted payload = Granted(grant) with { Stage = WorkspaceGranted.Pending, TraverseFolders = traverseFolders, HardLinkedFiles = hardLinkedFiles };
        EventPayload[] batch = consumption is null ? [payload] : [new ApprovalControlConsumed(consumption.ApprovalId, consumption.ActionDigest), payload];
        await AppendAsync(grant.WorkspaceId, batch, causation: null, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask WorkspaceVerifiedAsync(WorkspaceGrant grant, CancellationToken cancellationToken) =>
        await AppendAsync(grant.WorkspaceId, Granted(grant) with { Stage = WorkspaceGranted.Verified }, causation: null, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceGrant>> PendingWorkspaceGrantsAsync(CancellationToken cancellationToken)
    {
        var pending = new List<WorkspaceGrant>();
        foreach (WorkspaceGrant grant in await ActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await LastStageAsync(grant.WorkspaceId, cancellationToken).ConfigureAwait(false) is WorkspaceGranted.Pending)
            {
                pending.Add(grant);
            }
        }

        return pending;
    }

    private static WorkspaceGranted Granted(WorkspaceGrant grant) => new(
        grant.RootPath,
        grant.VolumeSerial.ToString("x16", CultureInfo.InvariantCulture),
        grant.FileId.ToString("x32", CultureInfo.InvariantCulture),
        grant.ReadSid,
        grant.WriteSid,
        grant.ProfileName,
        grant.PreGrantSddl);

    /// <summary>The stage of the last <c>workspace.granted</c> on the workspace's stream; only that event type is decoded.</summary>
    private async ValueTask<string?> LastStageAsync(WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        const int PageSize = 1024;
        StreamId stream = StreamId.ForWorkspace(workspaceId);
        StreamVersion after = StreamVersion.Empty;
        string? stage = null;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await _reader.ReadStreamAsync(stream, after, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                after = new StreamVersion(stored.StreamSeq);
                if (string.Equals(stored.Type, EventTypes.WorkspaceGranted, StringComparison.Ordinal)
                    && EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span) is WorkspaceGranted granted)
                {
                    stage = granted.Stage;
                }
            }

            if (page.Count < PageSize)
            {
                return stage;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask WorkspaceRevokedAsync(WorkspaceId workspaceId, CancellationToken cancellationToken) =>
        await AppendAsync(workspaceId, new WorkspaceRevoked(), causation: null, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask ToolchainGrantedAsync(ToolchainGrant grant, IReadOnlyList<string> traverseFolders, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        await AppendAsync(
            grant.RequestedFor,
            WithConsumption(consumption, new ToolchainGranted(grant.Path, grant.CapabilitySid, grant.PreGrantSddl, traverseFolders)),
            causation: null,
            cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask ToolchainRevokedAsync(ToolchainGrant grant, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        await AppendAsync(stream, WithConsumption(consumption, new ToolchainRevoked(grant.Path)), causation: null, cancellationToken).ConfigureAwait(false);

    /// <summary>The batch of <paramref name="change"/>, after the spending of <paramref name="consumption"/> when there is one.</summary>
    private static EventPayload[] WithConsumption(ControlConsumption? consumption, EventPayload change) =>
        consumption is null ? [change] : [new ApprovalControlConsumed(consumption.ApprovalId, consumption.ActionDigest), change];

    /// <inheritdoc />
    public ValueTask<EventId> LaunchedAsync(LaunchRequest request, LaunchReceipt receipt, CancellationToken cancellationToken)
    {
        var payload = new ContainmentLaunched(
            request.SessionId,
            receipt.Pid,
            request.Tier,
            receipt.TokenFacts.CapabilitySids,
            receipt.JobLimitsReadBack,
            receipt.ExecutablePath,
            receipt.ExecutableSha256,
            receipt.NetworkClasses,
            receipt.ExecutableVolumeSerial?.ToString("x16", CultureInfo.InvariantCulture),
            receipt.ExecutableFileId?.ToString("x32", CultureInfo.InvariantCulture),
            receipt.ExecutableSize);
        return AppendAsync(request.WorkspaceId, payload, causation: null, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask ExitedAsync(WorkspaceId workspaceId, EventId launched, int pid, ContainedExit exit, CancellationToken cancellationToken)
    {
        var payload = new ContainmentExited(pid, exit.ExitCode, exit.TimedOut, exit.PeakJobMemoryBytes, exit.TotalProcesses);
        await AppendAsync(workspaceId, payload, launched, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<WorkspaceGrant>> ActiveWorkspaceGrantsAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<WorkspaceGrantRow> rows = await _reader.ListActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false);
            return [.. rows.Select(static row => row.ToGrant())];
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<ToolchainGrant>> ActiveToolchainGrantsAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<ToolchainGrantRow> rows = await _reader.ListActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
            return [.. rows.Select(static row => row.ToGrant())];
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Waits for the call in progress, if any, and releases the adapter; the reader stays open.</summary>
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        _gate.Release();
        _gate.Dispose();
    }

    private ValueTask<EventId> AppendAsync(WorkspaceId workspaceId, EventPayload payload, EventId? causation, CancellationToken cancellationToken) =>
        AppendAsync(workspaceId, [payload], causation, cancellationToken);

    /// <summary>Appends <paramref name="payloads"/> as one batch; returns the id of the last.</summary>
    private async ValueTask<EventId> AppendAsync(WorkspaceId workspaceId, EventPayload[] payloads, EventId? causation, CancellationToken cancellationToken)
    {
        StreamId stream = StreamId.ForWorkspace(workspaceId);
        NewEvent[] offered = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(_ids), payload) with { CausationId = causation })];
        EventId id = offered[^1].Id;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                StreamVersion version = await _reader.GetStreamVersionAsync(stream, cancellationToken).ConfigureAwait(false);
                try
                {
                    await _writer.AppendAsync(new AppendBatch(stream, version, offered), cancellationToken).ConfigureAwait(false);
                    return id;
                }
                catch (JournalException conflict) when (conflict.Code == ErrorCodes.ConcurrencyConflict && attempt < MaxAttempts)
                {
                    // Another appender of this stream committed between the read and the append: read the version again.
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
