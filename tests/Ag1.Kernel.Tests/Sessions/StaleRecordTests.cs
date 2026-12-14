using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Sessions;

/// <summary>
/// A session whose record could not apply an event the journal accepted (audit 2026-12-02, part 6): the journal holds the event and
/// the record's version says it does, but the record lacks it. Before its next item the actor drops the record and loads it again
/// from the journal, as after a restart, so the next turn runs on a record equal to a freshly loaded one.
/// </summary>
public sealed class StaleRecordTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_record_that_could_not_apply_an_event_is_loaded_again_before_the_next_turn()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Hello."), ModelScript.Say("Again."));
        var spoiler = new SpoilingObserver();
        bench.Observer = spoiler;
        SessionActor session = await bench.StartSessionAsync();
        spoiler.Record = session.Record;

        // While the first answer streams, the record forgets its turns: applying the response then throws, once.
        Exception? first = await Record.ExceptionAsync(() => session.PromptAsync("first", Ct));
        TurnResult next = await session.PromptAsync("second", Ct);

        SessionRecord fresh = await SessionJournal.LoadAsync(bench.Ports.Reader, session.SessionId, Ct);
        Assert.True(first is not null || spoiler.Spoiled);
        Assert.Equal((TurnOutcome.EndTurn, "Again."), (next.Outcome, next.FinalText));
        Assert.Equal(Shape(fresh), Shape(session.Record));
        Assert.Equal(2, session.Record.Turns.Count);
    }

    /// <summary>What a record holds that the test compares: its version, last sequence, state and every turn.</summary>
    private static string Shape(SessionRecord record) =>
        $"v{record.Version.Value} s{record.LastSeq} {record.State} t{record.Tainted} p{record.PolicyRevision} " +
        string.Join(" | ", record.Turns.Select(static turn => $"{turn.Id} {turn.RequestsSent} {turn.Responses.Count} {turn.Outcome}"));

    /// <summary>Clears the record's turns once, as the first text of an answer arrives.</summary>
    private sealed class SpoilingObserver : ISessionObserver
    {
        public SessionRecord? Record { get; set; }

        public bool Spoiled { get; private set; }

        public void OnAssistantText(SessionId sessionId, TurnId turnId, string text)
        {
            if (!Spoiled && Record is { } record)
            {
                record.Turns.Clear();
                Spoiled = true;
            }
        }

        public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary)
        {
        }

        public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed)
        {
        }
    }
}
