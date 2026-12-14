using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Projection;
using Ag1.Journal.Reading;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal;

/// <summary>
/// Read-only access to a journal; a reader sees only committed events, and its calls are serialised (design spec
/// P1.4 item 8, revision 11). The reader of the process that holds the writer, <see cref="JournalWriter.Reader"/>,
/// runs every query on the journal task (CO-6). One opened with <see cref="SqliteJournal.OpenReader"/> has a
/// connection of its own, for a process without a writer, such as <c>ag1s-journal</c>.
/// </summary>
public sealed class JournalReader : IJournalReader
{
    /// <summary>The most events one read returns.</summary>
    public const int MaxPageSize = 4096;

    /// <summary>The most event types one <see cref="ReadStreamOfTypesAsync"/> filters by (audit 2026-12-02, J3).</summary>
    public const int MaxTypesPerRead = StreamQueries.MaxTypes;

    private readonly ReadPath _path;

    /// <summary>A reader on a connection of its own, which it closes when it is disposed.</summary>
    internal JournalReader(JournalTables tables) => _path = new OwnConnectionReads(tables);

    /// <summary>The reader of the process that holds <paramref name="writer"/>: its queries run on the journal task.</summary>
    internal JournalReader(JournalWriter writer) => _path = new JournalTaskReads(writer);

    /// <inheritdoc />
    public ValueTask<JournalHead> GetHeadAsync(CancellationToken cancellationToken) => _path.RunAsync(
        static tables =>
        {
            (Seq seq, Sha256Digest hash, Epoch epoch) = tables.Database.ReadHead();
            return new JournalHead(seq, hash, epoch);
        },
        cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<JournalEvent>> ReadAsync(Seq from, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxCount, MaxPageSize);
        return _path.RunAsync<IReadOnlyList<JournalEvent>>(
            tables => [.. tables.Events.Read(from.Value, maxCount).Select(static row => row.ToJournalEvent())],
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<JournalEvent>> ReadStreamAsync(StreamId stream, StreamVersion after, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxCount, MaxPageSize);
        return _path.RunAsync<IReadOnlyList<JournalEvent>>(
            tables => [.. tables.Events.ReadStream(stream, after.Value, maxCount).Select(static row => row.ToJournalEvent())],
            cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<StreamVersion> GetStreamVersionAsync(StreamId stream, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => new StreamVersion(tables.Events.StreamVersion(stream)), cancellationToken);

    /// <summary>Returns the session's projection row, or null when there is no such session.</summary>
    public ValueTask<SessionRow?> FindSessionAsync(SessionId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Sessions.Find(id), cancellationToken);

    /// <summary>Returns the operation's projection row, or null when there is no such operation.</summary>
    public ValueTask<OperationRow?> FindOperationAsync(OperationId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Operations.Find(id), cancellationToken);

    /// <summary>Returns the approval's projection row, or null when there is no such approval.</summary>
    public ValueTask<ApprovalRow?> FindApprovalAsync(ApprovalId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Approvals.Find(id), cancellationToken);

    /// <summary>How many approvals are requested or granted and not used: what a policy change would void.</summary>
    public ValueTask<int> CountWaitingApprovalsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Approvals.ListPending().Count, cancellationToken);

    /// <summary>Returns the ticket's projection row, or null when there is no such ticket.</summary>
    public ValueTask<TicketRow?> FindTicketAsync(TicketId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Tickets.Find(id), cancellationToken);

    /// <summary>Returns the workspace's grant row, active or revoked, or null when it was never granted.</summary>
    public ValueTask<WorkspaceGrantRow?> FindWorkspaceGrantAsync(WorkspaceId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.WorkspaceGrants.Find(id), cancellationToken);

    /// <summary>Returns every workspace grant this journal recorded, in force or revoked (plan revision 130, H9).</summary>
    public ValueTask<IReadOnlyList<WorkspaceGrantRow>> ListWorkspaceGrantsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<WorkspaceGrantRow>>(static tables => tables.WorkspaceGrants.ListAll(), cancellationToken);

    /// <summary>Returns every workspace grant that is in force.</summary>
    public ValueTask<IReadOnlyList<WorkspaceGrantRow>> ListActiveWorkspaceGrantsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<WorkspaceGrantRow>>(static tables => tables.WorkspaceGrants.ListActive(), cancellationToken);

    /// <summary>Returns every registered MCP server, enabled or not, by name (journal schema 9; plan revision 109, C8).</summary>
    public ValueTask<IReadOnlyList<McpServerRow>> ListMcpServersAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<McpServerRow>>(static tables => tables.Mcp.ListServers(), cancellationToken);

    /// <summary>Returns every approved or drifted MCP tool, by server and tool (journal schema 9; plan revision 109, C8).</summary>
    public ValueTask<IReadOnlyList<McpToolRow>> ListMcpToolsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<McpToolRow>>(static tables => tables.Mcp.ListTools(), cancellationToken);

    /// <summary>Returns the toolchain grant row of a directory, active or revoked, or null.</summary>
    public ValueTask<ToolchainGrantRow?> FindToolchainGrantAsync(string path, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.ToolchainGrants.Find(path), cancellationToken);

    /// <summary>Returns every toolchain grant that is in force.</summary>
    public ValueTask<IReadOnlyList<ToolchainGrantRow>> ListActiveToolchainGrantsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<ToolchainGrantRow>>(static tables => tables.ToolchainGrants.ListActive(), cancellationToken);

    /// <summary>Returns the operation proposed under an idempotency key, or null when none was.</summary>
    public ValueTask<OperationRow?> FindOperationByKeyAsync(Sha256Digest idempotencyKey, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Operations.FindByIdempotencyKey(idempotencyKey), cancellationToken);

    /// <summary>Returns the turn's projection row, or null when there is no such turn.</summary>
    public ValueTask<TurnRow?> FindTurnAsync(TurnId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Turns.Find(id), cancellationToken);

    /// <summary>Returns the open turn of a session, or null when it has none.</summary>
    public ValueTask<TurnRow?> FindOpenTurnAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Turns.FindOpen(session), cancellationToken);

    /// <summary>Returns the artifact's projection row, or null when there is no such artifact.</summary>
    public ValueTask<ArtifactRow?> FindArtifactAsync(ArtifactId id, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Artifacts.Find(id), cancellationToken);

    /// <summary>Returns every entry of a session's reduction ledger, in the order they were recorded.</summary>
    public ValueTask<IReadOnlyList<LedgerRow>> ListLedgerAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<LedgerRow>>(tables => tables.Ledger.ListSession(session), cancellationToken);

    /// <summary>Returns the row of one request the Host was asked to make for a tool, or null when there is none.</summary>
    public ValueTask<EgressRow?> FindEgressAsync(OperationId operation, int requestSeq, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Egress.Find(operation, requestSeq), cancellationToken);

    /// <summary>Returns every request the Host was asked to make, by operation and then by number.</summary>
    public ValueTask<IReadOnlyList<EgressRow>> ListEgressAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<EgressRow>>(static tables => tables.Egress.ListAll(), cancellationToken);

    /// <summary>Returns the task-state entries of a session, every status, in the order they were added.</summary>
    public ValueTask<IReadOnlyList<TaskEntryRow>> ListTaskEntriesAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<TaskEntryRow>>(tables => tables.TaskEntries.ListSession(session), cancellationToken);

    /// <summary>Returns a session's task-state focus, or null when there is no such session.</summary>
    public ValueTask<FocusRow?> FindFocusAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Focus.Find(session), cancellationToken);

    /// <summary>Returns the todo items of a session, every status, by position.</summary>
    public ValueTask<IReadOnlyList<TodoItemRow>> ListTodoItemsAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<TodoItemRow>>(tables => tables.TodoItems.ListSession(session), cancellationToken);

    /// <summary>Returns the episodes of a session, open and closed, in the order they were opened.</summary>
    public ValueTask<IReadOnlyList<EpisodeRow>> ListEpisodesAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<EpisodeRow>>(tables => tables.Episodes.ListSession(session), cancellationToken);

    /// <summary>Returns the leases of a session, in force and ended, by artifact.</summary>
    public ValueTask<IReadOnlyList<LeaseRow>> ListLeasesAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<LeaseRow>>(tables => tables.Leases.ListSession(session), cancellationToken);

    /// <summary>Returns the current version of a memory document, <c>workspace/&lt;wsp_id&gt;</c> or <c>user</c>; null before its first write.</summary>
    public ValueTask<MemoryDocRow?> FindMemoryAsync(string scopeKey, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Memory.Find(scopeKey), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<MemoryHead?> FindMemoryHeadAsync(string scopeKey, CancellationToken cancellationToken) =>
        await FindMemoryAsync(scopeKey, cancellationToken).ConfigureAwait(false) is { } row ? new MemoryHead(row.Version, row.Digest) : null;

    /// <inheritdoc />
    public ValueTask<bool> ResolvesAsync(string reference, SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Sessions.Find(session) is { } row && References.Resolves(reference, row, tables), cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ClosedEpisode>> ListClosedEpisodesAsync(WorkspaceId workspace, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<ClosedEpisode>>(
            tables => [.. tables.Episodes.ListClosedInWorkspace(workspace).Select(static row => new ClosedEpisode(row.EpisodeId, row.Title, Word(row.Outcome), row.Claims ?? "[]", row.ClosedSeq?.Value ?? 0))],
            cancellationToken);

    private static string Word(Contracts.Events.EpisodeOutcome? outcome) => outcome switch
    {
        Contracts.Events.EpisodeOutcome.Completed => "completed",
        Contracts.Events.EpisodeOutcome.Partial => "partial",
        Contracts.Events.EpisodeOutcome.Failed => "failed",
        _ => "abandoned",
    };

    /// <summary>Returns the verification receipts of a session, oldest first.</summary>
    public ValueTask<IReadOnlyList<ReceiptRow>> ListReceiptsAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<ReceiptRow>>(tables => tables.Receipts.ListSession(session), cancellationToken);

    /// <summary>Returns the background jobs of a session, in the order of their intents.</summary>
    public ValueTask<IReadOnlyList<JobRow>> ListJobsAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<JobRow>>(tables => tables.Jobs.ListSession(session), cancellationToken);

    /// <summary>Returns a goal, or null when there is no such goal.</summary>
    public ValueTask<GoalRow?> FindGoalAsync(GoalId goal, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Goals.Find(goal), cancellationToken);

    /// <summary>Returns the session's goal that is not completed or abandoned, or null when it has none.</summary>
    public ValueTask<GoalRow?> FindActiveGoalAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Goals.Active(session), cancellationToken);

    /// <summary>Returns the session's latest goal, active or ended, or null when it never had one (row D-P8-87).</summary>
    public ValueTask<GoalRow?> FindLatestGoalAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Goals.Latest(session), cancellationToken);

    /// <summary>
    /// The sequence number at which the goal's latest started operation that can change the workspace was proposed; 0 with none (row
    /// D-P8-87).
    /// </summary>
    public ValueTask<long> FindLastGoalChangeAsync(GoalRow goal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return _path.RunAsync(tables => tables.Goals.LastChange(goal.SessionId, goal.GoalId), cancellationToken);
    }

    /// <summary>How many turns ran while <paramref name="goal"/> was at work, and how the latest that ended ended (row D-P8-93).</summary>
    public ValueTask<(int Count, TurnOutcome? Last)> CountGoalTurnsAsync(GoalRow goal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return _path.RunAsync(tables => tables.Goals.Turns(goal), cancellationToken);
    }

    /// <summary>
    /// The time <paramref name="goal"/>'s wall-clock budget has counted at <paramref name="now"/>, as the journal counts it (plan
    /// departure of 2026-12-03): up to its end when it has ended, else up to now in the journal's current writer epoch; and whether it
    /// counts now (row D-P8-87).
    /// </summary>
    public ValueTask<(long ElapsedMs, bool Running)> ReadGoalClockAsync(GoalRow goal, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return _path.RunAsync(
            tables =>
            {
                long before = goal.OutcomeSeq is { } outcome ? outcome.Value + 1 : long.MaxValue;
                if (tables.Streams.GoalClock(StreamId.ForSession(goal.SessionId), goal.StartedSeq.Value, before) is not { } clock)
                {
                    return (0L, false);
                }

                if (goal.OutcomeSeq is not null)
                {
                    return (clock.CountedMs, false);
                }

                long epoch = tables.Database.ReadHead().Epoch.Value;
                return (clock.ElapsedMs(now, epoch), clock.AtWork && clock.LastEpoch == epoch);
            },
            cancellationToken);
    }

    /// <summary>Returns the plans submitted for a goal, in order.</summary>
    public ValueTask<IReadOnlyList<PlanRow>> ListPlansAsync(GoalId goal, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<PlanRow>>(tables => tables.Plans.ListGoal(goal), cancellationToken);

    /// <summary>Returns the children a session spawned, in the order they were spawned.</summary>
    public ValueTask<IReadOnlyList<SubagentRow>> ListSubagentsAsync(SessionId parent, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<SubagentRow>>(tables => tables.Subagents.ListParent(parent), cancellationToken);

    /// <summary>Returns the checkpoints of a child, in order.</summary>
    public ValueTask<IReadOnlyList<SubagentCheckpointRow>> ListSubagentCheckpointsAsync(SubagentId subagent, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<SubagentCheckpointRow>>(tables => tables.Subagents.ListCheckpoints(subagent), cancellationToken);

    /// <summary>Returns the compactions of a session, in the order they were reserved.</summary>
    public ValueTask<IReadOnlyList<CompactionRow>> ListCompactionsAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<CompactionRow>>(tables => tables.Compactions.ListSession(session), cancellationToken);

    /// <summary>Returns the reservations of a goal's budget, in the order they were made.</summary>
    public ValueTask<IReadOnlyList<BudgetEntryRow>> ListBudgetAsync(GoalId goal, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<BudgetEntryRow>>(tables => tables.Budget.ListGoal(goal), cancellationToken);

    /// <summary>Returns the repetition guard's records of a session, blocked and cleared ones included, in order.</summary>
    public ValueTask<IReadOnlyList<GuardObservationRow>> ListGuardAsync(SessionId session, CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<GuardObservationRow>>(tables => tables.Guard.ListSession(session), cancellationToken);

    /// <summary>Returns the goal an operation runs under, or null when it runs under none.</summary>
    public ValueTask<GoalId?> FindOperationGoalAsync(OperationId operation, CancellationToken cancellationToken) =>
        _path.RunAsync(tables => tables.Goals.GoalOf(operation), cancellationToken);

    /// <summary>Returns every session, closed ones included, in identifier order.</summary>
    public ValueTask<IReadOnlyList<SessionRow>> ListSessionsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<SessionRow>>(static tables => tables.Sessions.ListAll(), cancellationToken);

    /// <summary>
    /// Returns the cost meter's sums of the days from <paramref name="fromDay"/> to <paramref name="untilDay"/> (<c>yyyy-MM-dd</c>, both
    /// included), of every session, or of <paramref name="root"/> and its subagents (journal schema 11). One row per day, session,
    /// provider, model and currency: the read grows with those, never with the requests made.
    /// </summary>
    public ValueTask<IReadOnlyList<UsageDayRow>> ListUsageAsync(SessionId? root, string fromDay, string untilDay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fromDay);
        ArgumentNullException.ThrowIfNull(untilDay);
        return _path.RunAsync<IReadOnlyList<UsageDayRow>>(tables => tables.Usage.List(root, fromDay, untilDay), cancellationToken);
    }

    /// <summary>Returns every session with what <c>session.list</c> shows of it, in one read (audit 2026-12-02, J7).</summary>
    public ValueTask<IReadOnlyList<SessionListRow>> ListSessionSummariesAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<SessionListRow>>(static tables => tables.Streams.ListSessions(), cancellationToken);

    /// <summary>
    /// Returns the events of <paramref name="stream"/> after <paramref name="after"/> whose type is one of <paramref name="types"/>
    /// (at most <see cref="MaxTypesPerRead"/>), in stream order: no other event of the stream is read (audit 2026-12-02, J3).
    /// </summary>
    public ValueTask<IReadOnlyList<JournalEvent>> ReadStreamOfTypesAsync(StreamId stream, IReadOnlyList<string> types, StreamVersion after, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxCount, MaxPageSize);
        return _path.RunAsync<IReadOnlyList<JournalEvent>>(
            tables => [.. tables.Streams.ReadStreamOfTypes(stream, types, after.Value, maxCount).Select(static row => row.ToJournalEvent())],
            cancellationToken);
    }

    /// <summary>Returns the policy in force: the default policy until the user has changed it.</summary>
    public ValueTask<PolicyDocument> GetPolicyAsync(CancellationToken cancellationToken) =>
        _path.RunAsync(static tables => PolicyRules.Load(tables), cancellationToken);

    /// <summary>Returns every writer epoch, oldest first.</summary>
    public ValueTask<IReadOnlyList<EpochRow>> ListEpochsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync<IReadOnlyList<EpochRow>>(static tables => tables.Epochs.ListAll(), cancellationToken);

    /// <summary>Returns the row counts of every table, read as one snapshot.</summary>
    public ValueTask<JournalStatistics> GetStatisticsAsync(CancellationToken cancellationToken) => _path.RunAsync(
        static tables =>
        {
            tables.Database.BeginRead();
            try
            {
                return StatisticsQuery.Read(tables.Database);
            }
            finally
            {
                tables.Database.Rollback();
            }
        },
        cancellationToken);

    /// <summary>Returns the number of stored events.</summary>
    public ValueTask<long> CountEventsAsync(CancellationToken cancellationToken) =>
        _path.RunAsync(static tables => tables.Events.Count(), cancellationToken);

    /// <summary>Closes a reader that has a connection of its own; the writer's reader closes with the writer.</summary>
    public ValueTask DisposeAsync() => _path.DisposeAsync();
}
