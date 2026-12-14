using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The <c>task.*</c> rules of design spec P4.4 contracts 2 and 3 (plan revision 35, schema 6 D2): eight kinds,
/// bounded text, at most ten references that resolve in the session, a source for the five kinds that need one,
/// at most 50 active entries, only an active entry changes, and a focus that names an active blocker and a
/// verified checkpoint. Every refusal leaves the journal as it was.
/// </summary>
public sealed class TaskStateProjectionTests : OpenJournalTest
{
    private const string Hex = "6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";
    private const string File = "file:src/a.cs@sha256:" + Hex;
    private const int TaskStateLimit = 50;

    private static readonly Sha256Digest Text = Sha256Digest.Compute("output"u8);

    public static TheoryData<TaskEntryKind> SourcedKinds => [TaskEntryKind.Fact, TaskEntryKind.Observation, TaskEntryKind.Constraint, TaskEntryKind.Result, TaskEntryKind.Failure];

    public static TheoryData<TaskEntryKind> UnsourcedKinds => [TaskEntryKind.Hypothesis, TaskEntryKind.Decision, TaskEntryKind.Assumption];

    public static TheoryData<string> BadFiles =>
    [
        "file:/abs/a.cs@sha256:" + Hex,
        "file:C:/a.cs@sha256:" + Hex,
        "file:src\\a.cs@sha256:" + Hex,
        "file:src/../a.cs@sha256:" + Hex,
        "file:src//a.cs@sha256:" + Hex,
        "file:./a.cs@sha256:" + Hex,
        "file:@sha256:" + Hex,
        "file:src/a.cs@sha256:" + Hex.ToUpperInvariant(),
        "file:src/a.cs@sha256:" + Hex[..63],
        "file:src/a.cs",
        "url:https://example.com",
        "artifact",
        "",
    ];

    [Fact]
    public async Task An_entry_is_added_active_with_its_references_and_changes_only_while_active()
    {
        string artifact = "artifact:" + await OutputArtifactAsync();
        string receipt = "receipt:" + await SettledAsync();
        TaskEntryId fact = TaskEntryId.New(Journal.Ids);
        TaskEntryId hypothesis = TaskEntryId.New(Journal.Ids);

        AppendReceipt added = await Session.AppendAsync(
            new TaskAdded(fact, TaskEntryKind.Fact, "The parser reads UTF-8.", [File, artifact, receipt], Confidence.High, "read it"),
            new TaskAdded(hypothesis, TaskEntryKind.Hypothesis, "The bug is in the lexer.", []));
        AppendReceipt updated = await Session.AppendAsync(new TaskUpdated(fact, Statement: "The parser reads UTF-8 only.", Sources: [File]));
        await Session.AppendAsync(new TaskSuperseded(hypothesis, fact), new TaskResolved(fact));

        IReadOnlyList<TaskEntryRow> rows = await EntriesAsync();
        Assert.Equal(
            new TaskEntryRow(fact, Session.SessionId, TaskEntryKind.Fact, "The parser reads UTF-8 only.", Confidence.High, "read it", "[\"" + File + "\"]", TaskEntryStatus.Resolved, null, added.FirstSeq, new Seq(updated.FirstSeq.Value + 2)),
            rows[0]);
        Assert.Equal((TaskEntryStatus.Superseded, fact), (rows[1].Status, rows[1].SupersededBy));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskResolved(fact));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskUpdated(hypothesis, Statement: "No."));
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [MemberData(nameof(SourcedKinds))]
    public async Task A_kind_that_needs_a_source_is_refused_without_one(TaskEntryKind kind)
    {
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(TaskEntryId.New(Journal.Ids), kind, "Said.", []));

        await Session.AppendAsync(new TaskAdded(TaskEntryId.New(Journal.Ids), kind, "Said.", [File]));
    }

    [Theory]
    [MemberData(nameof(UnsourcedKinds))]
    public async Task A_kind_that_needs_no_source_is_accepted_without_one(TaskEntryKind kind)
    {
        await Session.AppendAsync(new TaskAdded(TaskEntryId.New(Journal.Ids), kind, "Said.", []));

        Assert.Single(await EntriesAsync());
    }

    [Fact]
    public async Task An_entry_outside_the_limits_of_contract_2_is_refused()
    {
        TaskEntryId id = TaskEntryId.New(Journal.Ids);

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.None, "Said.", []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.Decision, string.Empty, []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.Decision, new string('x', 601), []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.Fact, "Said.", [.. Enumerable.Repeat(File, 11)]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.Decision, "Said.", [], Confidence.None));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.Decision, "Said.", [], Reason: string.Empty));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(id, TaskEntryKind.Decision, "Said.", [], Reason: new string('x', 601)));

        await Session.AppendAsync(new TaskAdded(id, TaskEntryKind.Fact, new string('x', 600), [.. Enumerable.Repeat(File, 10)], Reason: new string('y', 600)));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new TaskAdded(id, TaskEntryKind.Decision, "Again.", []));
    }

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task A_reference_that_does_not_resolve_is_refused_and_nothing_is_stored(string reference)
    {
        Ag1Exception refused = await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Fact, "Said.", [reference]));

        Assert.Empty(await EntriesAsync());
        Assert.Contains("Cite a file as file:<path>@sha256:<64 hex>", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reference_to_a_row_resolves_only_when_the_row_is_this_sessions_and_has_what_the_form_needs()
    {
        OperationId unsettled = await Session.StartNewOperationAsync();
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId othersReceipt = await other.StartNewOperationAsync();
        await other.SucceedAsync(othersReceipt, Text);
        ArtifactId othersArtifact = ArtifactId.New(Journal.Ids);
        await other.AppendAsync(new ArtifactRecorded(othersArtifact, ArtifactKind.Output, Text, 6, "shell", othersReceipt, Selector: "output"));

        string[] unresolved =
        [
            "artifact:" + ArtifactId.New(Journal.Ids),
            "artifact:" + othersArtifact,
            "receipt:" + unsettled,
            "receipt:" + othersReceipt,
            "receipt:" + OperationId.New(Journal.Ids),
            "verify:" + VerificationId.New(Journal.Ids),
            "episode:" + EpisodeId.New(Journal.Ids),
            "artifact:not-an-id",
        ];
        foreach (string reference in unresolved)
        {
            await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Fact, "Said.", [reference]));
        }
    }

    [Fact]
    public async Task The_fifty_first_active_entry_is_refused_with_advice_that_can_be_followed_naming_the_oldest_active_entries()
    {
        var ids = new List<TaskEntryId>();
        for (int index = 0; index < TaskStateLimit; index++)
        {
            TaskEntryId id = TaskEntryId.New(Journal.Ids);
            ids.Add(id);
            await Session.AppendAsync(new TaskAdded(id, TaskEntryKind.Decision, $"Decision {index}.", []));
        }

        await Session.AppendAsync(new TaskResolved(ids[3]));
        await Session.AppendAsync(new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Decision, "One more, now that one is resolved.", []));

        Ag1Exception full = await RejectedAsync(ErrorCodes.ProjectionCapacity, new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Decision, "Too many.", []));
        // Audit of 2026-12-02, G14: a resolved entry cannot be superseded, so the advice is to resolve or update an active one.
        Assert.DoesNotContain(ids[3].ToString(), full.Message, StringComparison.Ordinal);
        Assert.Contains($"the active entries changed longest ago are {ids[0]}, {ids[1]}, {ids[2]}.", full.Message, StringComparison.Ordinal);
        Assert.Contains("resolve an entry that no longer matters (op resolve)", full.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorClass.Capacity, full.Class);
    }

    [Fact]
    public async Task An_update_must_change_something_keep_the_limits_and_name_an_active_entry_of_the_session()
    {
        TaskEntryId fact = TaskEntryId.New(Journal.Ids);
        await Session.AppendAsync(new TaskAdded(fact, TaskEntryKind.Fact, "Said.", [File]));
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskUpdated(fact));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskUpdated(fact, Sources: []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskUpdated(fact, Statement: new string('x', 601)));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TaskUpdated(TaskEntryId.New(Journal.Ids), Statement: "Said."));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new TaskUpdated(fact, Statement: "Mine now.")));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new TaskResolved(fact)));
    }

    [Fact]
    public async Task An_entry_is_superseded_only_by_another_active_entry_of_the_session()
    {
        TaskEntryId first = TaskEntryId.New(Journal.Ids);
        TaskEntryId second = TaskEntryId.New(Journal.Ids);
        await Session.AppendAsync(new TaskAdded(first, TaskEntryKind.Decision, "One.", []), new TaskAdded(second, TaskEntryKind.Decision, "Two.", []));

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskSuperseded(first, first));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TaskSuperseded(first, TaskEntryId.New(Journal.Ids)));
        await Session.AppendAsync(new TaskResolved(second));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskSuperseded(first, second));
    }

    [Fact]
    public async Task The_focus_names_only_an_active_failure_as_its_blocker_and_is_stated_whole()
    {
        TaskEntryId failure = TaskEntryId.New(Journal.Ids);
        TaskEntryId decision = TaskEntryId.New(Journal.Ids);
        await Session.AppendAsync(new TaskAdded(failure, TaskEntryKind.Failure, "The build fails.", [File]), new TaskAdded(decision, TaskEntryKind.Decision, "Use UTF-8.", []));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskFocusSet(BlockerId: decision));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TaskFocusSet(BlockerId: TaskEntryId.New(Journal.Ids)));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskFocusSet(Objective: new string('x', 601)));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TaskFocusSet(NextAction: string.Empty));
        await Session.AppendAsync(new TaskFocusSet(Objective: "Fix the build", NextAction: "read the log", BlockerId: failure));
        Assert.Equal(new FocusRow(Session.SessionId, "Fix the build", null, null, "read the log", failure, null), await FocusAsync());

        await Session.AppendAsync(new TaskFocusSet(Phase: "reading"));
        Assert.Equal(new FocusRow(Session.SessionId, null, "reading", null, null, null, null), await FocusAsync());
        await Session.AppendAsync(new TaskResolved(failure));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskFocusSet(BlockerId: failure));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_checkpoint_needs_a_result_with_a_passed_receipt_which_no_result_has_before_a_receipt_exists()
    {
        TaskEntryId result = TaskEntryId.New(Journal.Ids);
        TaskEntryId decision = TaskEntryId.New(Journal.Ids);
        await Session.AppendAsync(new TaskAdded(result, TaskEntryKind.Result, "It builds.", [File]), new TaskAdded(decision, TaskEntryKind.Decision, "Ship.", []));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskFocusSet(CheckpointId: result));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskFocusSet(CheckpointId: decision));
    }

    [Fact]
    public async Task The_task_state_of_a_closed_session_does_not_change()
    {
        TaskEntryId entry = TaskEntryId.New(Journal.Ids);
        await Session.AppendAsync(new TaskAdded(entry, TaskEntryKind.Decision, "One.", []));
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Decision, "Two.", []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskResolved(entry));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TaskFocusSet(Objective: "Late."));
    }

    private async Task<OperationId> SettledAsync()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(operation, Text);
        return operation;
    }

    private async Task<ArtifactId> OutputArtifactAsync()
    {
        OperationId operation = await SettledAsync();
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await Session.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, Text, 6, "shell", operation, Selector: "output"));
        return artifact;
    }

    private async Task<IReadOnlyList<TaskEntryRow>> EntriesAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListTaskEntriesAsync(Session.SessionId, Ct);
    }

    private async Task<FocusRow?> FocusAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.FindFocusAsync(Session.SessionId, Ct);
    }
}
