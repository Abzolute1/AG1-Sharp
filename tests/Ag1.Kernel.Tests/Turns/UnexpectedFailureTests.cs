using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Executor;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// A defect the Kernel did not expect (design spec §7.2, class <c>Bug</c>; audit 2026-12-02 K2, K5): it ends the turn it
/// happened in as failed, with nothing of that turn left running, or ends the one mailbox item it happened in; the session and
/// its actor go on.
/// </summary>
public sealed class UnexpectedFailureTests
{
    private const string Read = """{"path":"notes.txt"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_defect_while_the_answer_streams_fails_the_turn_with_a_bug_code_and_the_session_takes_the_next_prompt()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Hello."), ModelScript.Say("Again."));
        var observer = new FailingObserver();
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult failed = await session.PromptAsync("first", Ct).WaitAsync(Ct);
        TurnResult next = await session.PromptAsync("second", Ct).WaitAsync(Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.Unspecified, ErrorClass.Bug), (failed.Outcome, failed.Error, failed.Error!.Value.Class));
        Assert.Equal((TurnOutcome.EndTurn, "Again."), (next.Outcome, next.FinalText));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal([TurnOutcome.Failed, TurnOutcome.EndTurn], events.OfType<TurnEnded>().Select(static ended => ended.Outcome));
    }

    [Fact]
    public async Task A_presenter_that_fails_counts_as_no_answer_the_action_does_not_run_and_the_turn_goes_on()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", """{"command":"Get-ChildItem"}""")), ModelScript.Say("Understood."));
        bench.Presenter.Then(static (_, _) => throw new InvalidOperationException("the window closed"));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("list", Ct).WaitAsync(Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Understood."), (result.Outcome, result.FinalText));
        Assert.Empty(bench.Tools.ToolCalls);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<ApprovalExpired>());
        Assert.Single(events.OfType<OpExpired>());
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ApprovalExpired, Ag1.Kernel.Execution.RefusalWords.Expired), Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tool_host_that_fails_unexpectedly_after_the_start_leaves_the_effect_unknown_and_the_turn_goes_on()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", Read)), ModelScript.Say("Noted."));
        bench.Tools.On("read", static _ => throw new IOException("The pipe to the tool host broke."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("read it", Ct).WaitAsync(Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Noted."), (result.Outcome, result.FinalText));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(EffectCertainty.Unknown, Assert.Single(events.OfType<OpInterrupted>()).Effect);
        Assert.Contains("The action was interrupted before its outcome arrived.", Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
    }

    [Fact(Timeout = 60_000)]
    public async Task A_defect_while_the_mailbox_records_an_owners_stop_leaves_the_actor_taking_work()
    {
        SessionActor? session = null;
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            _ => ModelScript.Say("Started."),
            _ => ModelScript.Say("Still here."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        var catalog = new BreakingCatalog(bench.Catalog);
        bench.Catalog = catalog;
        await bench.SetModeAsync(SessionMode.Autonomous);
        session = await bench.StartSessionAsync();
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(JobCallTests.AnswerAsync(call, 1)));
        await session.PromptAsync("watch it", Ct);
        JobId job = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<JobIntent>()).JobId;

        catalog.Broken = true;
        session.RecordJobStop(job);
        _ = await session.DescribeAsync().WaitAsync(TestContext.Current.CancellationToken);
        catalog.Broken = false;
        TurnResult next = await session.PromptAsync("are you there?", Ct).WaitAsync(Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Still here."), (next.Outcome, next.FinalText));
    }

    /// <summary>An observer with a defect: it throws when it is first told of the model's text.</summary>
    private sealed class FailingObserver : ISessionObserver
    {
        private int _heard;

        public void OnAssistantText(SessionId sessionId, TurnId turnId, string text)
        {
            if (Interlocked.Increment(ref _heard) == 1)
            {
                throw new InvalidOperationException("The observer's list was changed while it was read.");
            }
        }

        public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary)
        {
        }

        public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed)
        {
        }
    }

    /// <summary>A catalog with a defect that can be switched on: preparing a call then throws what no Kernel code expects.</summary>
    private sealed class BreakingCatalog(IToolCatalog inner) : IToolCatalog
    {
        public bool Broken { get; set; }

        public IReadOnlyList<ToolCatalogEntry> Entries => inner.Entries;

        public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure) =>
            Broken ? throw new InvalidOperationException("The catalog is broken.") : inner.TryPrepare(tool, arguments, out call, out failure);

        public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) => inner.CommandDigest(call, environment);

        public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview) => inner.Describe(call, environment, preview);

        public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => inner.Render(receipt, resultDigest);

        public ResultSource? SourceOf(ToolReceipt receipt) => inner.SourceOf(receipt);
    }
}
