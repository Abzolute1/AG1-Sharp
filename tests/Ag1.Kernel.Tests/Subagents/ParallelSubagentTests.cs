using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Subagents;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Subagents;

/// <summary>
/// Parallel subagents (parallel subagents of 2026-12-03): the <c>task</c> calls of one answer run at the same time within the agents
/// limit, their results come back in call order, one child's failure is its own call's, cancelling the parent stops every child at
/// once, <c>waitFor</c> stops the rest once enough succeeded, and at a limit of 1, or for a self-hosted model, they run one after the
/// other as before.
/// </summary>
public sealed class ParallelSubagentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static IReadOnlyList<ModelEvent> Tasks(params string[] arguments) =>
        ModelScript.Call([.. arguments.Select((one, index) => ("t" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), "task", one))]);

    internal static string Explore(string prompt, string extra = "") => "{\"profile\":\"explore\",\"prompt\":\"" + prompt + "\"" + extra + "}";

    internal static async Task<KernelBench> BenchAsync(IModelProvider<ModelRequest, ModelEvent> model, int agents)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { Provider = ProviderProfile.AnthropicDefault, Agents = agents };
        await bench.SetModeAsync(SessionMode.Autonomous);
        return bench;
    }

    /// <summary>The most children of the parent that were running at once, from its stream.</summary>
    internal static int MostRunning(IReadOnlyList<EventPayload> events)
    {
        int running = 0, most = 0;
        foreach (EventPayload payload in events)
        {
            running += payload switch
            {
                SubagentSpawned => 1,
                SubagentCompleted or SubagentFailed or SubagentCancelled => -1,
                _ => 0,
            };
            most = Math.Max(most, running);
        }

        return most;
    }

    /// <summary>The tool results of a request, each from inside its envelope.</summary>
    internal static IReadOnlyList<string> Results(ModelRequest request) =>
        [.. request.Messages.OfType<ToolResultMessage>().Select(static message => message.Content)];

    [Fact]
    public async Task A_shared_spend_allowance_lets_the_child_which_can_release_it_finish_first()
    {
        RoutedModel model = new RoutedModel()
            .Route("Map the parts.", _ => Tasks(Explore("scout alpha"), Explore("scout beta"), Explore("scout gamma")), _ => ModelScript.Say("All mapped."))
            .Route("scout alpha", _ => ModelScript.Say("alpha found A"))
            .Route("scout beta", _ => ModelScript.Say("beta found B"))
            .Route("scout gamma", _ => ModelScript.Say("gamma found C"));
        await using KernelBench bench = await BenchAsync(model, agents: 3);
        var gate = new OneAtATime();
        bench.Spend = gate;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Map the parts.", Ct);
        Assert.Equal((TurnOutcome.EndTurn, "All mapped."), (result.Outcome, result.FinalText));
        Assert.True(gate.Waited);
        Assert.Equal(5, gate.Released);
        Assert.Equal(["Map the parts.", "scout alpha", "scout beta", "scout gamma", "Map the parts."], model.Order);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<SubagentCompleted>().Count());
    }

    private sealed class OneAtATime : ISpendCoordinator
    {
        private TaskCompletionSource? _held;

        public bool Waited { get; private set; }

        public int Released { get; private set; }

        public ValueTask<string?> RefusalAsync(Domain.Ids.SessionId session, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(null);

        public async ValueTask<IDisposable?> AdmitAsync(Domain.Ids.SessionId session, long ceilingPicos, Func<Task, CancellationToken, Task>? waitForRoom, CancellationToken cancellationToken)
        {
            await Task.Yield();
            while (_held is { } prior)
            {
                Waited = true;
                Task wait = waitForRoom is null ? prior.Task : waitForRoom(prior.Task, cancellationToken);
                await wait.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new Slot(this);
        }

        private sealed class Slot(OneAtATime owner) : IDisposable
        {
            public void Dispose()
            {
                TaskCompletionSource held = owner._held!;
                owner._held = null;
                owner.Released++;
                held.SetResult();
            }
        }
    }

    [Fact]
    public async Task Children_run_at_the_same_time_within_the_limit_and_their_results_come_back_in_call_order()
    {
        var betaAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RoutedModel model = new RoutedModel()
            .Route("Map the parts.", _ => Tasks(Explore("scout alpha"), Explore("scout beta"), Explore("scout gamma")), _ => ModelScript.Say("All mapped."))
            .RouteAsync("scout alpha", async (_, stop) =>
            {
                // Alpha's answer waits until beta has asked: the two are in flight together.
                await betaAsked.Task.WaitAsync(stop);
                return ModelScript.Say("alpha found A");
            })
            .RouteAsync("scout beta", (_, _) =>
            {
                betaAsked.TrySetResult();
                return Task.FromResult(ModelScript.Say("beta found B"));
            })
            .Route("scout gamma", _ => ModelScript.Say("gamma found C"));
        await using KernelBench bench = await BenchAsync(model, agents: 2);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Map the parts.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, "All mapped."), (turn.Outcome, turn.FinalText));
        Assert.Equal(2, model.MostInFlight);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<SubagentCompleted>().Count());
        Assert.Equal(2, MostRunning(events));

        // The third child starts only once one of the first two has ended.
        Assert.Equal(["Map the parts.", "scout alpha", "scout beta", "scout gamma", "Map the parts."], model.Order);
        IReadOnlyList<string> results = Results(model.Of("Map the parts.")[1]);
        Assert.Equal(3, results.Count);
        Assert.Contains("alpha found A", results[0], StringComparison.Ordinal);
        Assert.Contains("beta found B", results[1], StringComparison.Ordinal);
        Assert.Contains("gamma found C", results[2], StringComparison.Ordinal);
        Assert.Empty(session.RunningChildren);
    }

    [Fact]
    public async Task A_child_that_fails_is_its_own_calls_failure_and_the_others_finish()
    {
        RoutedModel model = new RoutedModel()
            .Route("Look twice.", _ => Tasks(Explore("scout short", ",\"turns\":1"), Explore("scout long")), _ => ModelScript.Say("One of two."))
            .Route("scout short", _ => CheckBench.Call("ls", "{}"))
            .Route("scout long", _ => ModelScript.Say("long found it"));
        await using KernelBench bench = await BenchAsync(model, agents: 4);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Look twice.", Ct);

        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains("limit of 1 turns", Assert.Single(events.OfType<SubagentFailed>()).Reason, StringComparison.Ordinal);
        Assert.Equal("long found it", Assert.Single(events.OfType<SubagentCompleted>()).Summary);
        IReadOnlyList<string> results = Results(model.Of("Look twice.")[1]);
        Assert.Contains("limit of 1 turns", results[0], StringComparison.Ordinal);
        Assert.Contains("long found it", results[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_the_parent_stops_every_running_child_at_once_and_starts_no_waiting_one()
    {
        SessionActor? session = null;
        int asked = 0;
        Func<ModelRequest, CancellationToken, Task<IReadOnlyList<ModelEvent>>> held = async (_, stop) =>
        {
            // Once all three ask at the same time, the owner cancels the turn.
            if (Interlocked.Increment(ref asked) == 3)
            {
                session!.CancelTurn();
            }

            await Waiting.UntilCancelledAsync(stop);
            throw new OperationCanceledException(stop);
        };
        RoutedModel model = new RoutedModel()
            .Route("Search everywhere.", _ => Tasks(Explore("scout one"), Explore("scout two"), Explore("scout three"), Explore("scout four")))
            .RouteAsync("scout one", held)
            .RouteAsync("scout two", held)
            .RouteAsync("scout three", held)
            .Route("scout four", _ => ModelScript.Say("never asked"));
        await using KernelBench bench = await BenchAsync(model, agents: 3);
        session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Search everywhere.", Ct);

        Assert.Equal(TurnOutcome.Cancelled, turn.Outcome);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<SubagentSpawned>().Count());
        Assert.All(events.OfType<SubagentFailed>(), static failed => Assert.Contains("parent's turn was cancelled", failed.Reason, StringComparison.Ordinal));
        Assert.Equal(3, events.OfType<SubagentFailed>().Count());
        Assert.DoesNotContain("scout four", model.Order, StringComparer.Ordinal);
        Assert.Empty(session.RunningChildren);
        Assert.Equal(TurnOutcome.Cancelled, Assert.Single(events.OfType<TurnEnded>()).Outcome);
    }

    [Fact]
    public async Task With_waitFor_the_children_still_running_are_stopped_and_those_waiting_are_never_started()
    {
        RoutedModel model = new RoutedModel()
            .Route("Find it fast.", _ => Tasks(Explore("scout quick", ",\"waitFor\":1"), Explore("scout slow"), Explore("scout late")), _ => ModelScript.Say("Found."))
            .Route("scout quick", _ => ModelScript.Say("quick found it"))
            .RouteAsync("scout slow", async (_, stop) =>
            {
                await Waiting.UntilCancelledAsync(stop);
                throw new OperationCanceledException(stop);
            })
            .Route("scout late", _ => ModelScript.Say("never asked"));
        await using KernelBench bench = await BenchAsync(model, agents: 2);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Find it fast.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Found."), (turn.Outcome, turn.FinalText));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<SubagentCompleted>());
        Assert.Single(events.OfType<SubagentCancelled>());
        Assert.Equal(2, events.OfType<SubagentSpawned>().Count());
        Assert.DoesNotContain("scout late", model.Order, StringComparer.Ordinal);
        IReadOnlyList<string> results = Results(model.Of("Find it fast.")[1]);
        Assert.Contains("quick found it", results[0], StringComparison.Ordinal);
        Assert.Contains(ParallelStep.EnoughSucceeded, results[1], StringComparison.Ordinal);
        Assert.Contains("was not started", results[2], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task At_a_limit_of_one_or_for_a_self_hosted_model_the_calls_run_one_after_the_other_as_before(int agents, bool selfHosted)
    {
        RoutedModel model = new RoutedModel()
            .Route("One by one.", _ => Tasks(Explore("scout first"), Explore("scout second")), _ => ModelScript.Say("Both."))
            .Route("scout first", _ => ModelScript.Say("first"))
            .Route("scout second", _ => ModelScript.Say("second"));
        await using KernelBench bench = await BenchAsync(model, agents);
        if (selfHosted)
        {
            bench.Options = bench.Options with { Provider = ProviderProfile.LocalDefault };
        }

        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("One by one.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(1, MostRunning(events));
        Assert.Equal(1, model.MostInFlight);

        // As before parallel steps: the first call's result is recorded before the second call is proposed.
        int firstEnded = CheckBench.Index(events, static payload => payload is SubagentCompleted { Summary: "first" });
        int recorded = events.Select((payload, index) => (payload, index)).First(pair => pair.index > firstEnded && pair.payload is ContextRecorded).index;
        int secondProposed = events.Select((payload, index) => (payload, index)).Last(static pair => pair.payload is OpProposed { Kind: "task" }).index;
        Assert.True(recorded < secondProposed, "the first result was not recorded before the second call ran");
    }
}
