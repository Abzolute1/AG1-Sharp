using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The owner's message to a goal the harness carries on (2026-12-11, <c>goal.say</c>): queued while the chain of turns runs, it starts the
/// goal's next turn as the owner's words (<c>GoalTurn</c> absent), under the goal's request cap, and the harness's continuation follows it; it
/// neither counts as a turn that only answered nor ends a run of them. A message still waiting when the chain ends is refused with what
/// happened; one whose sender goes away is withdrawn; one given with a resume is the first turn of the chain; and a goal nothing carries on
/// refuses a message, naming the command that gives it.
/// </summary>
public sealed class GoalSayTests
{
    private const string Words = "Use the blue folder for the notes.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<ModelEvent> Look(int number) => Call("ls", "{\"path\":\"look" + number.ToString(CultureInfo.InvariantCulture) + "\"}");

    private static string Said(ModelRequest request) => request.Messages.OfType<UserMessage>().Last().Text;

    private static GoalSpec Goal() => new("Tidy the notes", [], GoalMode.Direct, Budgets: GoalBudgets.Unlimited);

    private static async Task<KernelBench> BenchAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        await AutonomousAsync(bench, model, "dotnet.exe");
        return bench;
    }

    [Fact]
    public async Task A_message_queued_while_the_goal_works_starts_its_next_turn_as_the_owners_words_and_the_harness_carries_on_after_it()
    {
        SessionActor? running = null;
        Task<TurnId>? given = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ => ModelScript.Say("Stopping here."),
            _ =>
            {
                given = running!.SayToGoalAsync(Words, Ct);
                return ModelScript.Say("One.");
            },
            _ => ModelScript.Say("Noted."),
            _ => ModelScript.Say("Two."),
            _ => ModelScript.Say("Three."),
            _ => ModelScript.Say("Four."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(), Ct);
        TurnId carried = await given!;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnStarted[] started = [.. events.OfType<TurnStarted>()];

        // The owner's turn is the third: no goal turn number, so it reads as the owner's; the harness's turns go on after it.
        Assert.Equal([null, 2, null, 4, 5], started.Select(static turn => turn.GoalTurn));
        Assert.Equal(started[2].TurnId, carried);
        Assert.Equal(Words, Said(model.Requests[3]));
        Assert.StartsWith(GoalDriver.Marker, Said(model.Requests[4]), StringComparison.Ordinal);

        // The idle count is untouched by it: one bare answer before it and two after end the chain, not three after it, nor two in all.
        Assert.Equal(5, events.OfType<TurnEnded>().Count());
        Assert.Equal(6, model.Requests.Count);
        Assert.Empty(events.OfType<GoalStalled>());
    }

    [Fact]
    public async Task The_owners_turn_works_under_the_goal_cut_at_the_requests_a_goal_turn_makes()
    {
        SessionActor? running = null;
        Task<TurnId>? given = null;
        var model = new ReactiveModel(
            [
                _ => Look(1),
                _ =>
                {
                    given = running!.SayToGoalAsync(Words, Ct);
                    return ModelScript.Say("Stopping here.");
                },
                .. Enumerable.Range(2, KernelOptions.GoalRequestsPerTurn).Select(static number => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Look(number))),
                _ => ModelScript.Say("One."),
                _ => ModelScript.Say("Two."),
                _ => ModelScript.Say("Three."),
            ]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(), Ct);
        TurnId owners = await given!;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(KernelOptions.GoalRequestsPerTurn, events.OfType<TurnModelRequested>().Count(requested => requested.TurnId == owners));
        Assert.Equal(TurnOutcome.RequestLimit, events.OfType<TurnEnded>().Single(ended => ended.TurnId == owners).Outcome);
        Assert.Equal([null, null, 3, 4, 5], events.OfType<TurnStarted>().Select(static turn => turn.GoalTurn));
    }

    [Fact]
    public async Task Several_messages_go_one_turn_each_in_the_order_they_were_given()
    {
        SessionActor? running = null;
        Task<TurnId>? first = null, second = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ =>
            {
                first = running!.SayToGoalAsync("First message.", Ct);
                second = running!.SayToGoalAsync("Second message.", Ct);
                return ModelScript.Say("Stopping here.");
            },
            _ => ModelScript.Say("Got the first."),
            _ => ModelScript.Say("Got the second."),
            _ => ModelScript.Say("One."),
            _ => ModelScript.Say("Two."),
            _ => ModelScript.Say("Three."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(), Ct);

        TurnStarted[] started = [.. (await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>()];
        Assert.Equal((started[1].TurnId, started[2].TurnId), (await first!, await second!));
        Assert.Equal(("First message.", "Second message."), (Said(model.Requests[2]), Said(model.Requests[3])));
    }

    [Fact]
    public async Task A_message_still_waiting_when_the_chain_ends_is_refused_with_what_happened_and_never_given()
    {
        SessionActor? running = null;
        Task<TurnId>? given = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ => ModelScript.Say("One."),
            _ => ModelScript.Say("Two."),
            _ => ModelScript.Say("Three."),
            _ =>
            {
                // The third bare answer in a row ends the chain before the message's turn could start.
                given = running!.SayToGoalAsync(Words, Ct);
                return ModelScript.Say("Four.");
            });
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(), Ct);
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => given!);

        Assert.Equal(ErrorCodes.GoalPhaseInvalid, refused.Code);
        Assert.Contains("before the message was given to the model, so it was not given", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"ag1s goal continue {session.SessionId} --say", refused.Message, StringComparison.Ordinal);
        Assert.Equal(5, model.Requests.Count);
        Assert.DoesNotContain(model.Requests, static request => request.Messages.OfType<UserMessage>().Any(static said => string.Equals(said.Text, Words, StringComparison.Ordinal)));

        // Nothing carries the goal on now: a message is refused at once, with the command that gives it.
        Ag1Exception now = await Assert.ThrowsAsync<Ag1Exception>(() => session.SayToGoalAsync(Words, Ct));
        Assert.Contains($"ag1s goal continue {session.SessionId} --say \"{Words}\"", now.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_whose_goal_is_cancelled_first_is_refused_and_one_whose_sender_went_away_is_withdrawn()
    {
        SessionActor? running = null;
        Task<TurnId>? kept = null, withdrawn = null;
        Task? cancelled = null;
        using var sender = new CancellationTokenSource();
        var model = new ReactiveModel(
            _ => Look(1),
            _ =>
            {
                withdrawn = running!.SayToGoalAsync("Never mind this one.", sender.Token);
                kept = running!.SayToGoalAsync(Words, Ct);
                sender.Cancel();
                return ModelScript.Say("Stopping here.");
            },
            _ =>
            {
                cancelled = running!.CancelGoalAsync("enough", Ct);
                return ModelScript.Say("Noted.");
            });
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(), Ct);
        await cancelled!;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => withdrawn!);

        // The withdrawn message never ran; the kept one was the next turn's, which the cancel stopped, so nothing was waiting at the end.
        TurnStarted[] started = [.. (await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>()];
        Assert.Equal(started[1].TurnId, await kept!);
        Assert.Equal(Words, Said(model.Requests[2]));
        Assert.DoesNotContain(model.Requests, static request => request.Messages.OfType<UserMessage>().Any(static said => string.Equals(said.Text, "Never mind this one.", StringComparison.Ordinal)));
        Assert.Equal(2, started.Length);
    }

    [Fact]
    public async Task A_message_queued_when_the_goal_is_cancelled_is_refused_naming_the_cancel()
    {
        SessionActor? running = null;
        Task<TurnId>? given = null;
        Task? cancelled = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ =>
            {
                given = running!.SayToGoalAsync(Words, Ct);
                cancelled = running!.CancelGoalAsync("enough", Ct);
                return ModelScript.Say("Stopping here.");
            });
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(), Ct);
        await cancelled!;
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => given!);

        Assert.Contains("is being cancelled, so the message was not given", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"ag1s session send {session.SessionId} --prompt", refused.Message, StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>());
    }

    [Fact]
    public async Task A_paused_goal_refuses_a_message_naming_resume_with_say_and_a_resume_with_one_makes_it_the_first_turn()
    {
        SessionActor? running = null;
        Task<GoalId>? pausing = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ =>
            {
                pausing = running!.PauseGoalAsync(Ct);
                return Look(2);
            },
            _ => ModelScript.Say("Back at it, in the blue folder."),
            _ => ModelScript.Say("One."),
            _ => ModelScript.Say("Two."),
            _ => ModelScript.Say("Three."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        running = session;
        var owner = new Owner(bench, session.SessionId);

        await session.StartGoalAsync(Goal(), Ct);
        await pausing!;
        Ag1Exception paused = await Assert.ThrowsAsync<Ag1Exception>(() => session.SayToGoalAsync(Words, Ct));

        await session.ResumeGoalAsync(owner.AskAsync, Ct);
        OwnerMessage message = session.Message(Words);
        Task<TurnResult> carried = session.ContinueGoalAsync(message, Ct);
        TurnId first = await message.Given;
        await carried;

        Assert.Contains("is paused (the user paused it), so nothing carries it on and the message was not given", paused.Message, StringComparison.Ordinal);
        Assert.Contains($"ag1s goal resume {session.SessionId} --say \"{Words}\"", paused.Message, StringComparison.Ordinal);
        TurnStarted[] started = [.. (await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>()];
        Assert.Equal([null, null, 3, 4, 5], started.Select(static turn => turn.GoalTurn));
        Assert.Equal(started[1].TurnId, first);
        Assert.Equal(Words, Said(model.Requests[2]));
        Assert.StartsWith(GoalDriver.Marker, Said(model.Requests[3]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_with_no_goal_refuses_a_message_and_an_empty_one_is_refused_as_a_prompt_is()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Hello."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        Ag1Exception none = await Assert.ThrowsAsync<Ag1Exception>(() => session.SayToGoalAsync(Words, Ct));
        MalformedValueException empty = await Assert.ThrowsAsync<MalformedValueException>(() => session.SayToGoalAsync("  ", Ct));

        Assert.Contains("has no goal, so the message was not given", none.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.TextMalformed, empty.Code);
    }

    [Fact]
    public async Task In_a_goal_with_an_accepted_plan_the_owners_turn_is_shown_the_tools_of_the_work_and_the_step_gate_holds_as_in_a_goal_turn()
    {
        // The plan of PlanStepTests: S1 writes src/store.js and is done only once `node --test test/store.test.js` passed.
        const string Steps =
            """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"exports":["createStore"],"check":"node --test test/store.test.js","expect":"pass 3"},{"text":"Write the page","produces":["site/index.html"],"check":"node test/page.js","after":["S1"]}]}""";
        const string CloseS1 = """{"op":"update","match_text":"S1: Write the store","status":"done"}""";
        SessionActor? running = null;
        Task<TurnId>? given = null;
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build the page"}"""),
            _ =>
            {
                given = running!.SayToGoalAsync(Words, Ct);
                return ModelScript.Say("Accepted; starting on S1.");
            },
            _ => Call("todo", CloseS1),
            _ => ModelScript.Say("Noted."),
            _ => Call("todo", CloseS1),
            _ => ModelScript.Say("One."),
            _ => ModelScript.Say("Two."),
            _ => ModelScript.Say("Three."),
            _ => ModelScript.Say("Four."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        await PlanStepTests.StartAsync(bench, model, static call => ScriptedToolHost.RunAsync(call, "tests 3\npass 3\n", 0));
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(new GoalSpec("Build the page", [], GoalMode.PlanFirst, Budgets: GoalBudgets.Unlimited), Ct);
        TurnId owners = await given!;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnStarted[] started = [.. events.OfType<TurnStarted>()];
        Assert.Equal(started[1].TurnId, owners);
        Assert.Null(started[1].GoalTurn);
        Assert.Equal(3, started[2].GoalTurn);

        // Request 3 opens the owner's turn and request 5 the harness's next goal turn: the same tools, the work's, todo among them.
        Assert.Equal(Words, Said(model.Requests[3]));
        Assert.StartsWith(GoalDriver.Marker, Said(model.Requests[5]), StringComparison.Ordinal);
        string[] ownerTools = [.. model.Requests[3].Tools.Select(static tool => tool.Name).Order(StringComparer.Ordinal)];
        Assert.Contains("todo", ownerTools, StringComparer.Ordinal);
        Assert.Equal([.. model.Requests[5].Tools.Select(static tool => tool.Name).Order(StringComparer.Ordinal)], ownerTools);

        // The step gate refuses closing S1 before its check passed, in the owner's turn as in the goal turn after it.
        string inOwners = Result(model, 4), inGoals = Result(model, 6);
        Assert.Contains("AG1-GOL-004", inOwners, StringComparison.Ordinal);
        Assert.Contains("S1's check has not run", inOwners, StringComparison.Ordinal);
        Assert.Contains("AG1-GOL-004", inGoals, StringComparison.Ordinal);
        Assert.Contains("S1's check has not run", inGoals, StringComparison.Ordinal);
        Assert.DoesNotContain(events.OfType<TodoUpdated>(), static updated => updated.Status == TodoStatus.Done);
    }

    /// <summary>An owner who approves every question, journaling it and the grant as the Host does.</summary>
    private sealed class Owner(KernelBench bench, SessionId session)
    {
        public async Task<ControlConsumption> AskAsync(OwnerQuestion question, CancellationToken _)
        {
            var id = ApprovalId.New(bench.Journal.Ids);
            await bench.AppendToSessionAsync(session, new ApprovalControlRequested(id, question.Subject, question.ActionDigest, question.PolicyRevision), new ApprovalGranted(id));
            return new ControlConsumption(id, question.ActionDigest);
        }
    }
}
