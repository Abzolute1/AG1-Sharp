using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The reads that no longer walk whole streams (audit 2026-12-02, J3, J7, J13): every session for <c>session.list</c> in one
/// query, answering what the per-session reads answered, and a stream's events of given types only.
/// </summary>
public sealed class StreamQueryTests : OpenJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("Fix the parser"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_first_prompt_remains_the_title_when_images_and_messages_mix(bool imageFirst)
    {
        var image = new SessionImageCreated(TurnId.New(Journal.Ids), Prompt, Surface, 512, 512, Edited: true);
        var text = new TurnStarted(TurnId.New(Journal.Ids), Surface, 12, Surface, Session.Policy);
        var done = new TurnEnded(text.TurnId, TurnOutcome.EndTurn);
        if (imageFirst)
        {
            await Session.AppendAsync(image, text, done);
        }
        else
        {
            await Session.AppendAsync(text, done, image);
        }

        SessionListRow row = Assert.Single(await Writer.Reader.ListSessionSummariesAsync(Ct));
        Assert.Equal(imageFirst ? image : null, row.OpeningImage);
        Assert.Equal(text, row.FirstTurn);
        Assert.False(row.TurnOpen);
    }

    [Fact]
    public async Task One_query_lists_each_sessions_last_time_open_turn_goal_and_title_events_as_the_per_session_reads_do()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new SessionWorkspaceMutated());
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 14, Surface, Session.Policy));
        SessionScript idle = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        Journal.Clock.Advance(TimeSpan.FromMinutes(3));
        await idle.AppendAsync(new SessionWorkspaceMutated());

        IReadOnlyList<SessionListRow> listed = await Writer.Reader.ListSessionSummariesAsync(Ct);

        Assert.Equal((await Writer.Reader.ListSessionsAsync(Ct)).Select(static row => row.SessionId), listed.Select(static row => row.SessionId));
        foreach (SessionListRow row in listed)
        {
            SessionRow session = (await Writer.Reader.FindSessionAsync(row.SessionId, Ct))!;
            IReadOnlyList<JournalEvent> tail = await Writer.Reader.ReadAsync(session.LastSeq, 1, Ct);
            Assert.Equal(tail[0].OccurredUtc, row.LastActivityUtc);
            Assert.Equal(await Writer.Reader.FindOpenTurnAsync(row.SessionId, Ct) is not null, row.TurnOpen);
            Assert.Equal((await Writer.Reader.FindActiveGoalAsync(row.SessionId, Ct))?.Phase, row.GoalPhase);
            Assert.Equal((session.State, session.Tainted, session.Mode, session.WorkspaceId), (row.State, row.Tainted, row.Mode, row.WorkspaceId));
        }

        SessionListRow first = listed.Single(row => row.SessionId == Session.SessionId);
        Assert.Equal((true, turn, Prompt), (first.TurnOpen, first.FirstTurn!.TurnId, first.FirstTurn.Prompt));
        Assert.Null(first.FirstGoal);
        SessionListRow second = listed.Single(row => row.SessionId == idle.SessionId);
        Assert.Equal((false, (TurnStarted?)null, SessionState.Active), (second.TurnOpen, second.FirstTurn, second.State));
    }

    [Fact]
    public async Task The_title_events_are_looked_for_among_a_sessions_first_256_events_only()
    {
        EventPayload[] filler = [.. Enumerable.Range(0, 255).Select(static _ => (EventPayload)new SessionWorkspaceMutated())];
        await Session.AppendAsync(filler);
        await Session.AppendAsync(new TurnStarted(TurnId.New(Journal.Ids), Prompt, 14, Surface, Session.Policy));

        SessionListRow row = Assert.Single(await Writer.Reader.ListSessionSummariesAsync(Ct));

        // session.created is event 1, the filler 2 to 256, the turn's start 257: past the window, as before J7.
        Assert.Null(row.FirstTurn);
    }

    [Fact]
    public async Task A_read_of_given_types_returns_those_alone_in_stream_order_from_a_version_on()
    {
        TodoItemId first = TodoItemId.New(Journal.Ids);
        TodoItemId second = TodoItemId.New(Journal.Ids);
        await Session.AppendAsync(new TodoAdded(first, "Read the lexer", 0), new SessionWorkspaceMutated(), new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Decision, "Keep the parser", []));
        await Session.AppendAsync(new SessionWorkspaceMutated(), new TodoAdded(second, "Write the test", 1), new TodoUpdated(first, Status: TodoStatus.Done));

        IReadOnlyList<JournalEvent> todos = await Writer.Reader.ReadStreamOfTypesAsync(Session.Stream, [EventTypes.TodoAdded, EventTypes.TodoUpdated], StreamVersion.Empty, 10, Ct);
        IReadOnlyList<JournalEvent> later = await Writer.Reader.ReadStreamOfTypesAsync(Session.Stream, [EventTypes.TodoAdded, EventTypes.TaskAdded], new StreamVersion(todos[0].StreamSeq), 10, Ct);

        Assert.Equal([EventTypes.TodoAdded, EventTypes.TodoAdded, EventTypes.TodoUpdated], todos.Select(static stored => stored.Type), StringComparer.Ordinal);
        Assert.True(todos.Select(static stored => stored.StreamSeq).SequenceEqual(todos.Select(static stored => stored.StreamSeq).Order()));
        Assert.Equal([EventTypes.TaskAdded, EventTypes.TodoAdded], later.Select(static stored => stored.Type), StringComparer.Ordinal);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await Writer.Reader.ReadStreamOfTypesAsync(Session.Stream, [.. Enumerable.Repeat(EventTypes.TodoAdded, JournalReader.MaxTypesPerRead + 1)], StreamVersion.Empty, 10, Ct));
    }

    [Fact]
    public void The_listing_spells_the_title_types_and_the_session_stream_as_their_constants_do()
    {
        // The statement is a constant (CA2100); these are what it spells out.
        Assert.Equal(("goal.started", "turn.started"), (EventTypes.GoalStarted, EventTypes.TurnStarted));
        SessionId session = SessionId.New(Journal.Ids);
        Assert.Equal("session/" + TypedId.Format(session), StreamId.ForSession(session).Value);
        Assert.Equal(256, SessionListRow.TitleWindow);
    }
}
