using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// A failed turn always says why, and it is always on record (the owner's turn of 2026-12-13 ended with only "The turn failed."): whatever
/// ends a turn as failed, its code and a sentence are in the turn's result, the observer is told the cause for the Host's log, the turn
/// still ends, and the session takes its next prompt.
/// </summary>
public sealed class FailedTurnWordsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_provider_failure_ends_the_turn_with_its_code_and_words_and_the_observer_is_told()
    {
        var model = new ReactiveModel(
            static _ => throw new ProviderException(ErrorCodes.ProviderUnavailable, "The provider is down."),
            static _ => ModelScript.Say("Back."));
        var observer = new FailureWatch();
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult failed = await session.PromptAsync("Hello.", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable), (failed.Outcome, failed.Error));
        Assert.Contains("The provider is down.", failed.ErrorMessage, StringComparison.Ordinal);
        (TurnId turn, ErrorCode code, string said, Exception cause) = Assert.Single(observer.Failed);
        Assert.Equal((failed.TurnId, ErrorCodes.ProviderUnavailable, failed.ErrorMessage), (turn, code, said));
        Assert.IsType<ProviderException>(cause);
        await TakesTheNextPromptAsync(session);
    }

    [Fact]
    public async Task An_ag1_exception_on_a_tool_s_way_ends_the_turn_with_its_code_and_words_and_the_observer_is_told()
    {
        var observer = new FailureWatch();
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")), ModelScript.Say("Back."));
        bench.Observer = observer;
        bench.Tools.Files["notes.txt"] = "notes";
        // From the read on, the blob store refuses what it is given, as a full disk does: the journal cannot hold what the tool did.
        RefusingBlobs? refusing = null;
        bench.WrapBlobs = blobs => refusing ??= new RefusingBlobs(blobs);
        bench.Tools.BeforeExecute = call =>
        {
            refusing!.Refuse = string.Equals(call.Tool, "read", StringComparison.Ordinal);
            return Task.CompletedTask;
        };
        SessionActor session = await bench.StartSessionAsync();

        TurnResult failed = await session.PromptAsync("Read the notes.", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.JournalStorageFailure), (failed.Outcome, failed.Error));
        Assert.Equal(RefusingBlobs.Words, failed.ErrorMessage);
        (TurnId turn, ErrorCode code, _, Exception cause) = Assert.Single(observer.Failed);
        Assert.Equal((failed.TurnId, ErrorCodes.JournalStorageFailure), (turn, code));
        Assert.IsType<Ag1Exception>(cause, exactMatch: false);
        refusing!.Refuse = false;
        await TakesTheNextPromptAsync(session);
    }

    [Fact]
    public async Task A_defect_of_the_harness_ends_the_turn_saying_what_it_was_and_the_observer_is_given_the_exception()
    {
        var observer = new FailureWatch { BreakOnToolCall = true };
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")), ModelScript.Say("Back."));
        bench.Observer = observer;
        bench.Tools.Files["notes.txt"] = "notes";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult failed = await session.PromptAsync("Read the notes.", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.Unspecified), (failed.Outcome, failed.Error));
        Assert.Equal(
            "A fault in AG1 Sharp itself stopped this turn (InvalidOperationException: The observer broke.). Nothing more was sent to the model; the session takes your next message.",
            failed.ErrorMessage);
        (TurnId turn, ErrorCode code, string said, Exception cause) = Assert.Single(observer.Failed);
        Assert.Equal((failed.TurnId, ErrorCodes.Unspecified, failed.ErrorMessage), (turn, code, said));
        Assert.Equal("The observer broke.", Assert.IsType<InvalidOperationException>(cause).Message);
        Assert.NotNull(cause.StackTrace);
        observer.BreakOnToolCall = false;
        await TakesTheNextPromptAsync(session);
    }

    [Fact]
    public void A_defect_s_message_is_cut_and_kept_to_one_line()
    {
        string said = TurnFailure.Defect(new InvalidOperationException("first\nsecond " + new string('x', 900)));

        Assert.DoesNotContain('\n', said);
        Assert.Contains("first second ", said, StringComparison.Ordinal);
        Assert.Contains(new string('x', TurnFailure.MaxMessage - "first second ".Length) + "…", said, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', TurnFailure.MaxMessage), said, StringComparison.Ordinal);
    }

    private static async Task TakesTheNextPromptAsync(SessionActor session)
    {
        TurnResult next = await session.PromptAsync("Again.", Ct);
        Assert.Equal(TurnOutcome.EndTurn, next.Outcome);
        Assert.Equal("Back.", next.FinalText);
    }

    /// <summary>An observer that keeps every failed turn it is told of, and can break on a tool call as a defect would.</summary>
    private sealed class FailureWatch : ISessionObserver
    {
        public List<(TurnId Turn, ErrorCode Code, string Said, Exception Cause)> Failed { get; } = [];

        public bool BreakOnToolCall { get; set; }

        public void OnAssistantText(SessionId sessionId, TurnId turnId, string text)
        {
        }

        public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary)
        {
            if (BreakOnToolCall)
            {
                throw new InvalidOperationException("The observer broke.");
            }
        }

        public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed)
        {
        }

        public void OnTurnFailed(SessionId sessionId, TurnId turnId, ErrorCode code, string said, Exception cause) => Failed.Add((turnId, code, said, cause));
    }

    /// <summary>A blob store that refuses what it is given while <see cref="Refuse"/> is set, as a full disk does.</summary>
    private sealed class RefusingBlobs(Domain.Ports.IBlobStore inner) : Domain.Ports.IBlobStore
    {
        public const string Words = "The disk is full; nothing more was stored.";

        public bool Refuse { get; set; }

        public ValueTask<Domain.Ports.BlobReference> PutAsync(Stream content, CancellationToken cancellationToken) =>
            Refuse ? throw new Ag1Exception(ErrorCodes.JournalStorageFailure, Words) : inner.PutAsync(content, cancellationToken);

        public ValueTask<Stream> OpenReadAsync(Domain.Primitives.Sha256Digest digest, CancellationToken cancellationToken) => inner.OpenReadAsync(digest, cancellationToken);

        public ValueTask<bool> ExistsAsync(Domain.Primitives.Sha256Digest digest, CancellationToken cancellationToken) => inner.ExistsAsync(digest, cancellationToken);
    }
}
