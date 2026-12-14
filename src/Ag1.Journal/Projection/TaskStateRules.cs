using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the <c>task.*</c> events (design spec P4.4 contracts 2 and 3; plan revision 35,
/// design notes D2): a session's task state is at most 50 active entries, each of one of the
/// eight kinds, bounded, with resolvable references; only an active entry changes; the focus names only an active
/// blocker and a verified checkpoint.
/// </summary>
internal static class TaskStateRules
{
    /// <summary>The most active entries a session's task state holds.</summary>
    public const int MaxActive = 50;

    /// <summary>The longest statement, reason or focus text, in UTF-16 units.</summary>
    public const int MaxText = 600;

    /// <summary>The most references an entry carries.</summary>
    public const int MaxSources = 10;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The task state of");
        switch (payload)
        {
            case TaskAdded added:
                Add(added, session, context, tables);
                break;
            case TaskUpdated updated:
                Update(updated, session, context, tables);
                break;
            case TaskResolved resolved:
                tables.TaskEntries.Write(Active(resolved.EntryId, session, tables) with { Status = TaskEntryStatus.Resolved, UpdatedSeq = context.Seq });
                break;
            case TaskSuperseded superseded:
                Supersede(superseded, session, context, tables);
                break;
            case TaskFocusSet focus:
                SetFocus(focus, session, tables);
                break;
        }
    }

    /// <summary>Whether an entry of <paramref name="kind"/> must name at least one source (contract 2).</summary>
    public static bool NeedsSource(TaskEntryKind kind) =>
        kind is TaskEntryKind.Fact or TaskEntryKind.Observation or TaskEntryKind.Constraint or TaskEntryKind.Result or TaskEntryKind.Failure;

    /// <summary>Refuses a statement, its sources and its confidence unless they keep the limits of contract 2.</summary>
    public static void RequireClaim(TaskEntryKind kind, string statement, IReadOnlyList<string> sources, Confidence? confidence, SessionRow session, JournalTables tables)
    {
        if (kind == TaskEntryKind.None || statement.Length is 0 or > MaxText || sources.Count > MaxSources || confidence == Confidence.None)
        {
            throw Reject.InvalidPayload($"An entry has one of the eight kinds, a statement of 1 to {MaxText} UTF-16 units, at most {MaxSources} sources and a confidence when it gives one.");
        }

        if (NeedsSource(kind) && sources.Count == 0)
        {
            // 2026-12-11: a weak model read the earlier wording ("add sources with one of ...") and dropped its note; this says what to send.
            string named = kind switch
            {
                TaskEntryKind.Fact => "fact",
                TaskEntryKind.Observation => "observation",
                TaskEntryKind.Constraint => "constraint",
                TaskEntryKind.Result => "result",
                _ => "failure",
            };
            throw Reject.InvalidPayload(
                $"An entry of kind {named} names at least one source; nothing was recorded. Send the same call again with \"sources\": "
                + "[\"file:<path>@sha256:<the sha256 read showed for it>\"] (or artifact:<id>, receipt:<opn id>, verify:<vrf id>, episode:<id>), "
                + "or with \"kind\": \"decision\", which needs none.");
        }

        foreach (string source in sources)
        {
            References.Require(source, session, tables);
        }
    }

    private static void Add(TaskAdded added, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (tables.TaskEntries.Find(added.EntryId) is not null)
        {
            throw Reject.AlreadyExists($"Task-state entry {added.EntryId}");
        }

        RequireClaim(added.Kind, added.Statement, added.Sources, added.Confidence, session, tables);
        RequireReason(added.Reason);
        if (tables.TaskEntries.CountActive(session.SessionId) >= MaxActive)
        {
            // Audit of 2026-12-02, G14: the advice names what can be done, to active entries, and which ones to look at first.
            List<string> oldest = tables.References.OldestActive(session.SessionId);
            throw new JournalException(
                ErrorCodes.ProjectionCapacity,
                $"The task state of session {session.SessionId} holds {MaxActive} active entries already, the most it holds. Before adding another, "
                + "resolve an entry that no longer matters (op resolve), or fold the new statement into an entry it belongs with (op update)"
                + (oldest.Count > 0 ? $"; the active entries changed longest ago are {string.Join(", ", oldest)}." : "."));
        }

        tables.TaskEntries.Write(new TaskEntryRow(
            added.EntryId,
            session.SessionId,
            added.Kind,
            added.Statement,
            added.Confidence,
            added.Reason,
            References.Canonical(added.Sources),
            TaskEntryStatus.Active,
            SupersededBy: null,
            context.Seq,
            context.Seq));
    }

    private static void Update(TaskUpdated updated, SessionRow session, in EventContext context, JournalTables tables)
    {
        TaskEntryRow entry = Active(updated.EntryId, session, tables);
        if (updated.Statement is null && updated.Confidence is null && updated.Reason is null && updated.Sources is null)
        {
            throw Reject.InvalidPayload($"An update of entry {updated.EntryId} changes at least one member.");
        }

        string statement = updated.Statement ?? entry.Statement;
        IReadOnlyList<string> sources = updated.Sources ?? Stored(entry.Sources);
        RequireClaim(entry.Kind, statement, sources, updated.Confidence ?? entry.Confidence, session, tables);
        RequireReason(updated.Reason);
        tables.TaskEntries.Write(entry with
        {
            Statement = statement,
            Confidence = updated.Confidence ?? entry.Confidence,
            Reason = updated.Reason ?? entry.Reason,
            Sources = References.Canonical(sources),
            UpdatedSeq = context.Seq,
        });
    }

    private static void Supersede(TaskSuperseded superseded, SessionRow session, in EventContext context, JournalTables tables)
    {
        TaskEntryRow entry = Active(superseded.EntryId, session, tables);
        if (superseded.By == superseded.EntryId)
        {
            throw Reject.InvalidPayload("An entry is superseded by another entry.");
        }

        _ = Active(superseded.By, session, tables);
        tables.TaskEntries.Write(entry with { Status = TaskEntryStatus.Superseded, SupersededBy = superseded.By, UpdatedSeq = context.Seq });
    }

    private static void SetFocus(TaskFocusSet focus, SessionRow session, JournalTables tables)
    {
        if (new[] { focus.Objective, focus.Phase, focus.Subgoal, focus.NextAction }.Any(static text => text is { Length: 0 or > MaxText }))
        {
            throw Reject.InvalidPayload($"Each text of the focus is 1 to {MaxText} UTF-16 units when it is given.");
        }

        if (focus.BlockerId is { } blocker && Active(blocker, session, tables).Kind != TaskEntryKind.Failure)
        {
            throw Reject.Precondition(
                $"blocker_id names an active entry of kind failure, and {blocker} is not one: leave blocker_id out, or add the failure first (op add, kind failure) and name its id.");
        }

        if (focus.CheckpointId is { } checkpoint
            && Active(checkpoint, session, tables) is var entry
            && (entry.Kind != TaskEntryKind.Result || !Stored(entry.Sources).Any(source => References.IsPassedReceipt(source, session, tables))))
        {
            throw Reject.Precondition(
                $"checkpoint_id names an active entry of kind result that cites a passed check as verify:<vrf id>, and {checkpoint} is not one: leave checkpoint_id out, "
                + "or add that result first (op add, kind result) and name its id.");
        }

        tables.Focus.Set(new FocusRow(session.SessionId, focus.Objective, focus.Phase, focus.Subgoal, focus.NextAction, focus.BlockerId, focus.CheckpointId));
    }

    /// <summary>The entry, which must be an active entry of this session.</summary>
    private static TaskEntryRow Active(TaskEntryId entryId, SessionRow session, JournalTables tables)
    {
        TaskEntryRow entry = tables.TaskEntries.Find(entryId) is { } found && found.SessionId == session.SessionId
            ? found
            : throw new JournalException(ErrorCodes.EntityNotFound, $"Task-state entry {entryId} does not exist in this session: op get returns the ids of the active entries.");
        return entry.Status == TaskEntryStatus.Active
            ? entry
            : throw Reject.Precondition($"Task-state entry {entryId} is {entry.Status}, and only an active entry changes: add a new entry (op add) instead; op get returns the active ones.");
    }

    private static void RequireReason(string? reason)
    {
        if (reason is { Length: 0 or > MaxText })
        {
            throw Reject.InvalidPayload($"A reason is 1 to {MaxText} UTF-16 units when it is given.");
        }
    }

    private static List<string> Stored(string sources) =>
        [.. System.Text.Json.JsonDocument.Parse(sources).RootElement.EnumerateArray().Select(static element => element.GetString()!)];
}
