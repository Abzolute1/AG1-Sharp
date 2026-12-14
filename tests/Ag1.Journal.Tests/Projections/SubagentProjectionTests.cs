using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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
/// Subagents (design spec P4.4 contract 14, §7.3.5 subagent; plan revision 35, schema 6 D8): a child is spawned by
/// its parent's started <c>task</c> operation, named after it, within its limits; it runs as a session of its own,
/// created on its own stream for exactly that child; a child spawns no child; a parent runs sixteen at most (parallel subagents of
/// 2026-12-03; four while a parent ran one at a time); only an implement child claims paths, and a child's part is one there is; a child
/// checkpoints within its turns with references of its own session; its result is its own artifact; recovery suspends
/// a running child, which runs again only as a new run.
/// </summary>
public sealed class SubagentProjectionTests : GoalJournalTest
{
    private static readonly SubagentLimits Limits = new(12, 300_000, 200_000);
    private static readonly Sha256Digest Output = Sha256Digest.Compute("output"u8);

    [Fact]
    public async Task A_child_runs_as_its_own_session_checkpoints_and_completes_with_its_own_result()
    {
        SubagentSpawned spawned = await SpawnAsync();
        SessionScript child = await ChildAsync(spawned);
        ArtifactId found = await ArtifactOfAsync(child);

        await Session.AppendAsync(new SubagentRunning(spawned.SubagentId, 1));
        await Session.AppendAsync(new SubagentCheckpointed(spawned.SubagentId, 1, "Read the build script.", []));
        await Session.AppendAsync(new SubagentRunning(spawned.SubagentId, 1));
        await Session.AppendAsync(new SubagentCheckpointed(spawned.SubagentId, 2, "Found the failing test.", ["artifact:" + found]));
        await Session.AppendAsync(new SubagentCompleted(spawned.SubagentId, found, "The test fails on a culture-specific date."));

        SubagentRow row = Assert.Single(await SubagentsAsync());
        Assert.Equal((SubagentState.Completed, 1, 2, found, "The test fails on a culture-specific date."), (row.State, row.Run, row.Turns, row.ResultArtifactId, row.Summary));
        IReadOnlyList<SubagentCheckpointRow> checkpoints = await CheckpointsAsync(spawned.SubagentId);
        Assert.Equal([1, 2], checkpoints.Select(static c => c.CheckpointNo));
        Assert.Equal("[\"artifact:" + found + "\"]", checkpoints[1].EvidenceRefs);
        await using (JournalReader reader = Journal.OpenReader())
        {
            SessionRow? created = await reader.FindSessionAsync(spawned.ChildSessionId, Ct);
            Assert.Equal((Session.SessionId, spawned.SubagentId), (created?.ParentSessionId, created?.SubagentId));
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_child_is_spawned_by_a_started_task_operation_named_after_it_within_its_limits()
    {
        OperationId task = await Session.StartNewOperationAsync("task");
        OperationId shell = await Session.StartNewOperationAsync("shell");
        OperationId proposed = await Session.ProposeAsync(kind: "task");
        SubagentSpawned good = new(IdOf(task), task, SubagentProfile.Explore, SessionId.New(Journal.Ids), Limits);

        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { SubagentId = SubagentId.New(Journal.Ids) });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Profile = SubagentProfile.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Limits = Limits with { Turns = 0 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Limits = Limits with { Turns = 26 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Limits = Limits with { Turns = SubagentLimits.NoLimitCount - 1 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Limits = Limits with { WallClockMs = 0 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Limits = Limits with { Tokens = 0 } });
        await RejectedAsync(ErrorCodes.PreconditionViolated, good with { SubagentId = IdOf(shell), OperationId = shell });
        await RejectedAsync(ErrorCodes.PreconditionViolated, good with { SubagentId = IdOf(proposed), OperationId = proposed });
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, good with { ChildSessionId = Session.SessionId });
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, good with { ChildSessionId = other.SessionId });

        await Session.AppendAsync(good with { Limits = new SubagentLimits(25, 300_000, 200_000) });
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, good);
    }

    [Fact]
    public async Task A_child_without_limits_is_spawned_and_checkpoints_past_the_old_turn_limit()
    {
        // Row D-P8-124: each limit is optional, none at its type's largest value, as a goal's budgets.
        OperationId task = await Session.StartNewOperationAsync("task");
        SubagentSpawned spawned = new(IdOf(task), task, SubagentProfile.Implement, SessionId.New(Journal.Ids), SubagentLimits.Of(null));
        await Session.AppendAsync(spawned);
        await ChildAsync(spawned);

        await Session.AppendAsync(new SubagentRunning(spawned.SubagentId, 1));
        await Session.AppendAsync(new SubagentCheckpointed(spawned.SubagentId, 40, "Forty requests in.", []));

        SubagentRow row = Assert.Single(await SubagentsAsync());
        Assert.Equal((SubagentLimits.NoLimitCount, SubagentLimits.NoLimit, SubagentLimits.NoLimit, 40), (row.Limits.Turns, row.Limits.WallClockMs, row.Limits.Tokens, row.Turns));
        Assert.False(row.Limits.LimitsTurns || row.Limits.LimitsTime || row.Limits.LimitsTokens);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_parent_runs_at_most_sixteen_children_at_once()
    {
        var children = new List<SubagentSpawned>();
        for (int child = 0; child < 16; child++)
        {
            children.Add(await SpawnAsync());
        }

        OperationId seventeenth = await Session.StartNewOperationAsync("task");
        SubagentSpawned extra = new(IdOf(seventeenth), seventeenth, SubagentProfile.Implement, SessionId.New(Journal.Ids), Limits);

        Ag1Exception full = await RejectedAsync(ErrorCodes.ProjectionCapacity, extra);
        Assert.Equal(ErrorClass.Capacity, full.Class);
        await Session.AppendAsync(new SubagentCancelled(children[0].SubagentId));
        await Session.AppendAsync(extra);
    }

    [Fact]
    public async Task Only_an_implement_child_claims_paths_and_a_part_and_an_item_are_ones_there_are()
    {
        OperationId task = await Session.StartNewOperationAsync("task");
        SubagentSpawned good = new(IdOf(task), task, SubagentProfile.Implement, SessionId.New(Journal.Ids), Limits, ["src/a.cs", "docs"], SubagentRoles.Build, 2);

        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Profile = SubagentProfile.Explore });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Claims = [] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Claims = [""] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Claims = [.. Enumerable.Range(0, 33).Select(static index => "f" + index.ToString(CultureInfo.InvariantCulture))] });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Role = "boss" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Role = SubagentRoles.Scout });
        await RejectedAsync(ErrorCodes.PayloadInvalid, good with { Item = 0 });

        await Session.AppendAsync(good);
        Assert.Single(await SubagentsAsync());

        // The claims, the part and the item are kept as given, in the payload's one form.
        NewEvent written = EventRegistry.CreateEvent(EventId.New(Journal.Ids), good);
        Assert.Equal(good, EventRegistry.Decode(written.Type, written.SchemaVersion, written.Payload.Span));
    }

    [Fact]
    public async Task A_child_spawns_no_child()
    {
        SubagentSpawned spawned = await SpawnAsync();
        SessionScript child = await ChildAsync(spawned);
        OperationId task = await child.StartNewOperationAsync("task");

        await JournalAssert.RejectedAsync(
            Journal,
            ErrorCodes.PreconditionViolated,
            () => child.AppendAsync(new SubagentSpawned(IdOf(task), task, SubagentProfile.Explore, SessionId.New(Journal.Ids), Limits)));
    }

    [Fact]
    public async Task A_child_session_is_created_only_for_its_spawned_subagent_in_its_parents_workspace()
    {
        SubagentSpawned spawned = await SpawnAsync();
        SessionScript child = Session.ForNewSession(spawned.ChildSessionId);
        SessionScript stranger = Session.ForNewSession(SessionId.New(Journal.Ids));
        var created = new SessionCreated(Session.WorkspaceId, Session.Policy, ParentSessionId: Session.SessionId, SubagentId: spawned.SubagentId);

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PayloadInvalid, () => child.AppendAsync(created with { SubagentId = null }));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PayloadInvalid, () => child.AppendAsync(created with { ParentSessionId = null }));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => child.AppendAsync(created with { SubagentId = SubagentId.New(Journal.Ids) }));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => child.AppendAsync(created with { ParentSessionId = SessionId.New(Journal.Ids) }));
        SessionScript impostor = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        await JournalAssert.RejectedAsync(
            Journal, ErrorCodes.PreconditionViolated, () => child.AppendAsync(created with { ParentSessionId = impostor.SessionId, WorkspaceId = impostor.WorkspaceId }));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => stranger.AppendAsync(created));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => child.AppendAsync(created with { WorkspaceId = WorkspaceId.New(Journal.Ids) }));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => child.AppendAsync(created with { Mode = Domain.Policy.SessionMode.ReadOnly }));
        await child.AppendAsync(created);

        await Session.AppendAsync(new SubagentRunning(spawned.SubagentId, 1));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => stranger.AppendAsync(created));

        SubagentSpawned cancelled = await SpawnAsync();
        await Session.AppendAsync(new SubagentCancelled(cancelled.SubagentId));
        await JournalAssert.RejectedAsync(
            Journal, ErrorCodes.PreconditionViolated, () => Session.ForNewSession(cancelled.ChildSessionId).AppendAsync(created with { SubagentId = cancelled.SubagentId }));
        SubagentSpawned orphan = await SpawnAsync();
        await Session.AppendAsync(new SessionClosed());
        await JournalAssert.RejectedAsync(
            Journal, ErrorCodes.PreconditionViolated, () => Session.ForNewSession(orphan.ChildSessionId).AppendAsync(created with { SubagentId = orphan.SubagentId }));
    }

    [Fact]
    public async Task A_child_runs_checkpoints_and_ends_only_along_its_machine()
    {
        SubagentSpawned spawned = await SpawnAsync();
        SubagentId id = spawned.SubagentId;
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SubagentRunning(id, 1));
        SessionScript child = await ChildAsync(spawned);
        ArtifactId mine = await ArtifactOfAsync(child);
        ArtifactId parents = await ArtifactAsync();

        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentCheckpointed(id, 1, "Too early.", []));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentCompleted(id, mine, "Too early."));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SubagentRunning(id, 2));
        await RejectedAsync(ErrorCodes.EntityNotFound, new SubagentRunning(SubagentId.New(Journal.Ids), 1));
        await Session.AppendAsync(new SubagentRunning(id, 1));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentRunning(id, 1));

        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 0, "A summary.", []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 13, "A summary.", []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 1, string.Empty, []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 1, new string('s', 2_001), []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 1, "A summary.", [.. Enumerable.Repeat("artifact:" + mine, 21)]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 1, "A summary.", ["artifact:" + parents]));
        await Session.AppendAsync(new SubagentCheckpointed(id, 3, "A summary.", [.. Enumerable.Repeat("artifact:" + mine, 20)]));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentCheckpointed(id, 3, "Twice without running.", []));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SubagentRunning(id, 2));
        await Session.AppendAsync(new SubagentRunning(id, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(id, 2, "Earlier than the last.", []));
        await Session.AppendAsync(new SubagentCheckpointed(id, 3, "The same turn again.", []));

        await RejectedAsync(ErrorCodes.EntityNotFound, new SubagentCompleted(id, parents, "Someone else's result."));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCompleted(id, mine, string.Empty));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentFailed(id, string.Empty));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentSuspended(id));
        await Session.AppendAsync(new SubagentFailed(id, "AG1-SUB-001"));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentCancelled(id));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentRunning(id, 2));

        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new SubagentCancelled(id)));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Recovery_suspends_a_running_child_which_runs_again_only_as_a_new_run()
    {
        SubagentSpawned running = await SpawnAsync();
        await ChildAsync(running);
        await Session.AppendAsync(new SubagentRunning(running.SubagentId, 1));
        await Session.AppendAsync(new SubagentCheckpointed(running.SubagentId, 1, "Half way.", []));
        SubagentSpawned waiting = await SpawnAsync();

        await ReopenAsync();
        await Session.AppendAsync(new SessionResumed());

        IReadOnlyList<SubagentRow> rows = await SubagentsAsync();
        Assert.Equal([SubagentState.Suspended, SubagentState.Spawned], rows.Select(static row => row.State));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SubagentRunning(running.SubagentId, 1));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentSuspended(waiting.SubagentId));
        await Session.AppendAsync(new SubagentRunning(running.SubagentId, 2));
        Assert.Equal(2, (await SubagentsAsync())[0].Run);
        await RejectedAsync(ErrorCodes.IllegalTransition, new SubagentSuspended(running.SubagentId));
        await Session.AppendAsync(new SubagentCancelled(waiting.SubagentId));
        JournalAssert.Valid(Journal);
    }

    private static SubagentId IdOf(OperationId operation)
    {
        string hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(operation.ToString())));
        return SubagentId.FromValue(UInt128.Parse(hex[..32], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private async Task<SubagentSpawned> SpawnAsync()
    {
        OperationId task = await Session.StartNewOperationAsync("task");
        var spawned = new SubagentSpawned(IdOf(task), task, SubagentProfile.Explore, SessionId.New(Journal.Ids), Limits);
        await Session.AppendAsync(spawned);
        return spawned;
    }

    private async Task<SessionScript> ChildAsync(SubagentSpawned spawned)
    {
        SessionScript child = Session.ForNewSession(spawned.ChildSessionId);
        await child.AppendAsync(new SessionCreated(Session.WorkspaceId, Session.Policy, ParentSessionId: Session.SessionId, SubagentId: spawned.SubagentId));
        return child;
    }

    private async Task<ArtifactId> ArtifactOfAsync(SessionScript session)
    {
        OperationId operation = await session.StartNewOperationAsync();
        await session.SucceedAsync(operation, Output);
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await session.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, Output, 6, "shell", operation, Selector: "output"));
        return artifact;
    }

    private async Task<IReadOnlyList<SubagentRow>> SubagentsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListSubagentsAsync(Session.SessionId, Ct);
    }

    private async Task<IReadOnlyList<SubagentCheckpointRow>> CheckpointsAsync(SubagentId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListSubagentCheckpointsAsync(id, Ct);
    }
}
