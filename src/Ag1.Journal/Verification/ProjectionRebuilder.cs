using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Projection;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Verification;

/// <summary>
/// Rebuilds every projection from the events alone, in a private in-memory database, by re-applying the same
/// rules the writer used. Comparing the result with the stored projections proves they are exactly what the
/// event log implies (design spec AC-1.13). Salvage rebuilds the projections of a new journal file the same way
/// (audit J1).
/// </summary>
internal sealed class ProjectionRebuilder : IDisposable
{
    private readonly JournalDatabase? _scratch;
    private readonly JournalTables _tables;
    private readonly Dictionary<int, long> _firstSeqOfEpoch = [];
    private readonly BatchScope _noBatch = new();

    /// <summary>Rebuilds into a private in-memory database of its own.</summary>
    public ProjectionRebuilder()
    {
        _scratch = JournalDatabase.OpenScratch();
        _tables = new JournalTables(_scratch);
        _scratch.Begin();
    }

    /// <summary>Rebuilds into <paramref name="target"/>, inside the transaction its owner keeps open; disposing leaves it alone.</summary>
    public ProjectionRebuilder(JournalTables target) => _tables = target;

    /// <summary>Applies one stored event. Throws the rule's own error when the event could not have been appended.</summary>
    public void Apply(StoredEvent row)
    {
        _firstSeqOfEpoch.TryAdd(row.Epoch, row.Seq);
        EventPayload payload = EventRegistry.Decode(row.Type, row.SchemaVersion, row.Payload);
        StreamId stream = StreamId.Parse(row.Stream);
        if (!EventRegistry.DescriptorOf(payload).BelongsOn(stream.Kind))
        {
            throw new JournalException(ErrorCodes.BatchInvalid, $"'{row.Type}' is stored on stream {stream}, where it does not belong.");
        }

        DateTimeOffset occurred = UtcTimestamp.Parse(row.OccurredUtc);
        switch (payload)
        {
            case EpochOpened opened:
                ApplyEpochOpened(opened, row, occurred);
                break;
            case EpochClosed closed:
                Require(
                    closed.Epoch == row.Epoch && _tables.Epochs.TryEnd(new Epoch(closed.Epoch), EpochState.Closed, occurred, new Seq(row.Seq)),
                    "journal.epoch_closed does not close the open epoch");
                break;
            case RecoveryCompleted:
                break;
            case SecretSet or SecretDeleted:
                // The vault's own record; its table is no projection (plan revision 90, C35).
                break;
            default:
                var context = new EventContext(new Seq(row.Seq), new Epoch(row.Epoch), occurred, stream, _noBatch, row.StreamSeq, Replaying: true);
                Require(ProjectionRules.Apply(payload, context, _tables).ReplayOf is null, "a stored event repeats an earlier one");
                if (_scratch is not null && stream.Kind == StreamKind.Session)
                {
                    // A goal's clock is counted from its session's earlier events (plan departure of 2026-12-03): the private
                    // database keeps their type, epoch and time, without their payload.
                    _tables.Events.Insert(row with { Payload = [] });
                }

                break;
        }
    }

    /// <summary>Describes the first difference between the rebuilt projections and <paramref name="stored"/>, or null when they are equal.</summary>
    public string? FirstDifference(JournalTables stored) =>
        Difference("epochs", _tables.Epochs.ListAll(), stored.Epochs.ListAll())
        ?? Difference("sessions", _tables.Sessions.ListAll(), stored.Sessions.ListAll())
        ?? Difference("operations", _tables.Operations.ListAll(), stored.Operations.ListAll())
        ?? Difference("approvals", _tables.Approvals.ListAll(), stored.Approvals.ListAll())
        ?? Difference("tickets", _tables.Tickets.ListAll(), stored.Tickets.ListAll())
        ?? Difference("workspace_grants", _tables.WorkspaceGrants.ListAll(), stored.WorkspaceGrants.ListAll())
        ?? Difference("toolchain_grants", _tables.ToolchainGrants.ListAll(), stored.ToolchainGrants.ListAll())
        ?? Difference("turns", _tables.Turns.ListAll(), stored.Turns.ListAll())
        ?? Difference("policy", _tables.Policy.ListAll(), stored.Policy.ListAll())
        ?? Difference("mcp_servers", _tables.Mcp.ListServers(), stored.Mcp.ListServers())
        ?? Difference("mcp_tools", _tables.Mcp.ListTools(), stored.Mcp.ListTools())
        ?? Difference("policy_rules", _tables.Policy.ListRules(), stored.Policy.ListRules())
        ?? Difference("artifacts", _tables.Artifacts.ListAll(), stored.Artifacts.ListAll())
        ?? Difference("context_ledger", _tables.Ledger.ListAll(), stored.Ledger.ListAll())
        ?? Difference("egress_requests", _tables.Egress.ListAll(), stored.Egress.ListAll())
        ?? Difference("policy_egress", _tables.Policy.ListEgress(), stored.Policy.ListEgress())
        ?? Difference("task_entries", _tables.TaskEntries.ListAll(), stored.TaskEntries.ListAll())
        ?? Difference("session_focus", _tables.Focus.ListAll(), stored.Focus.ListAll())
        ?? Difference("todo_items", _tables.TodoItems.ListAll(), stored.TodoItems.ListAll())
        ?? Difference("episodes", _tables.Episodes.ListAll(), stored.Episodes.ListAll())
        ?? Difference("leases", _tables.Leases.ListAll(), stored.Leases.ListAll())
        ?? Difference("memory_docs", _tables.Memory.ListAll(), stored.Memory.ListAll())
        ?? Difference("verification_receipts", _tables.Receipts.ListAll(), stored.Receipts.ListAll())
        ?? Difference("jobs", _tables.Jobs.ListAll(), stored.Jobs.ListAll())
        ?? Difference("goals", _tables.Goals.ListAll(), stored.Goals.ListAll())
        ?? Difference("plans", _tables.Plans.ListAll(), stored.Plans.ListAll())
        ?? Difference("goal_plan_rules", _tables.PlanRevisions.ListRules(), stored.PlanRevisions.ListRules())
        ?? Difference("plan_revisions", _tables.PlanRevisions.ListRevisions(), stored.PlanRevisions.ListRevisions())
        ?? Difference("budget_entries", _tables.Budget.ListAll(), stored.Budget.ListAll())
        ?? Difference("guard_observations", _tables.Guard.ListAll(), stored.Guard.ListAll())
        ?? Difference("subagents", _tables.Subagents.ListAll(), stored.Subagents.ListAll())
        ?? Difference("subagent_checkpoints", _tables.Subagents.ListAllCheckpoints(), stored.Subagents.ListAllCheckpoints())
        ?? Difference("compactions", _tables.Compactions.ListAll(), stored.Compactions.ListAll())
        ?? Difference("operation_undo", _tables.Operations.ListUndoOutcomes(), stored.Operations.ListUndoOutcomes())
        ?? Difference("session_goals", _tables.Goals.ListSessionGoals(), stored.Goals.ListSessionGoals())
        ?? Difference("operation_goals", _tables.Goals.ListOperationGoals(), stored.Goals.ListOperationGoals());

    public void Dispose()
    {
        if (_scratch is not null)
        {
            _tables.Dispose();
            _scratch.Dispose();
        }
    }

    private static string? Difference<T>(string table, List<T> rebuilt, List<T> stored)
        where T : class
    {
        if (rebuilt.Count != stored.Count)
        {
            return $"table {table} has {stored.Count} rows but the events imply {rebuilt.Count}";
        }

        for (int index = 0; index < rebuilt.Count; index++)
        {
            if (!rebuilt[index].Equals(stored[index]))
            {
                return $"table {table} differs from the events: stored {stored[index]}, implied {rebuilt[index]}";
            }
        }

        return null;
    }

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new JournalException(ErrorCodes.ProjectionMismatch, $"The event log is inconsistent: {problem}.");
        }
    }

    private void ApplyEpochOpened(EpochOpened opened, StoredEvent row, DateTimeOffset occurred)
    {
        Require(opened.Epoch == row.Epoch, "journal.epoch_opened names a different epoch than the one that appended it");
        long firstSeq = _firstSeqOfEpoch[row.Epoch];
        if (opened.PreviousEpochState == EpochState.Fenced)
        {
            Require(
                _tables.Epochs.TryEnd(new Epoch(opened.PreviousEpoch), EpochState.Fenced, occurred, new Seq(firstSeq - 1)),
                "journal.epoch_opened fences an epoch that was not open");
        }

        _tables.Epochs.InsertOpen(new Epoch(opened.Epoch), occurred, opened.HostPid, opened.HostVersion, new Seq(firstSeq));
    }
}
