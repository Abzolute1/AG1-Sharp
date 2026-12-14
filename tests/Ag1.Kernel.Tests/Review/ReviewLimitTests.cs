using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Kernel.Review;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Reviewing;

/// <summary>
/// What bounds a review (2026-12-10): sixty requests and twenty minutes; a workspace it cannot change and an approval nobody gives; a goal
/// to review and the other verifiers' current passes before it runs at all; and what the earlier reviews of the goal leave the next.
/// </summary>
public sealed class ReviewLimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_reviewer_stops_at_its_sixtieth_request_and_the_review_fails_without_a_verdict()
    {
        Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] reading = [.. Enumerable.Range(1, ReviewRun.MostRequests + 5)
            .Select(static number => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Call("read", string.Create(CultureInfo.InvariantCulture, $$"""{"path":"notes{{number}}.txt"}"""))))];
        var model = new ReactiveModel([_ => AskForReview(), .. reading]);
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        // The review's request and sixty of the reviewer's; the next is the session's own, with the review's result.
        Assert.Contains("\"review\":\"failed\"", Result(model, 61), StringComparison.Ordinal);
        Assert.Contains("the review ended without a verdict: it reached its limit of 60 requests", Result(model, 61), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(60, events.OfType<SubagentCheckpointed>().Max(static checkpoint => checkpoint.Turn));
    }

    [Fact]
    public async Task A_reviewer_past_its_twenty_minutes_is_stopped_and_a_verdict_it_had_not_made_final_fails_the_review()
    {
        KernelBench? bench = null;
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => Verdict([], [EnoughChecked[0]]),
            _ =>
            {
                bench!.Journal.Clock.Advance(TimeSpan.FromMinutes(ReviewRun.MostMinutes));
                return Call("read", """{"path":"lib/greet.js"}""");
            },
            _ => ModelScript.Say("Reviewed."));
        await using (bench = await CreateAsync(model))
        {
            Work(bench, Module);
            SessionActor session = await bench.StartSessionAsync();

            await session.StartGoalAsync(Goal, Ct);

            string result = Result(model, 3);
            Assert.Contains("\"review\":\"failed\"", result, StringComparison.Ordinal);
            Assert.Contains("the review ended before its verdict was final: it ran out of its 20 minutes", result, StringComparison.Ordinal);
            Assert.Equal(4, model.Requests.Count);
        }
    }

    [Fact]
    public async Task A_main_turn_whose_review_runs_nineteen_minutes_goes_on_to_its_own_end()
    {
        // Nothing of the session's turn reads the clock while a check runs: no per-turn watchdog, no stall by time, and a Kernel tool
        // has no host timeout. Only the reviewer's own twenty minutes bound it.
        KernelBench? bench = null;
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ =>
            {
                bench!.Journal.Clock.Advance(TimeSpan.FromMinutes(ReviewRun.MostMinutes - 1));
                return RunGreet();
            },
            _ => RunShout(),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => Call("read", """{"path":"lib/greet.js"}"""),
            _ => ModelScript.Say("Reviewed and read."));
        await using (bench = await CreateAsync(model))
        {
            Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
            SessionActor session = await bench.StartSessionAsync();

            await session.StartGoalAsync(Goal, Ct);

            Assert.Contains("\"review\":\"passed\"", Result(model, 4), StringComparison.Ordinal);
            IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
            TurnEnded ended = Assert.Single(events.OfType<TurnEnded>());
            Assert.Equal("EndTurn", ended.Outcome.ToString());
            Assert.Equal(6, model.Requests.Count);
        }
    }

    [Fact]
    public async Task A_reviewer_cannot_write_its_commands_run_read_only_unasked_and_nobody_answers_for_it()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => Call("write", """{"path":"lib/greet.js","content":"","expectedSha256":"absent"}"""),
            _ => RunGreet(),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        // Interactive asks before every command a session runs with write access; a reviewer's run read-only, so none is asked.
        await bench.SetModeAsync(SessionMode.Interactive);
        Work(bench, Module, "Hello, Ada!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Contains("'write' is not a tool of this review", Result(model, 2), StringComparison.Ordinal);
        Assert.Contains("the workspace is read-only to it", Result(model, 2), StringComparison.Ordinal);
        Assert.Contains("Hello, Ada!", Result(model, 3), StringComparison.Ordinal);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "write");
        Assert.All(bench.Tools.ToolCalls, static call => Assert.Equal(Domain.Containment.ContainmentTier.ReadOnly, call.Tier));
        Assert.Empty(bench.Presenter.Shown);

        // Were anything of the reviewer's ever asked about, nobody would answer: the policy denies it at once (F-7), with its reason.
        Assert.False(ReviewPresenter.Nobody.IsAttached);
    }

    [Fact]
    public async Task A_review_runs_only_under_a_goal_and_after_every_other_pinned_verifier_has_a_current_pass()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => ModelScript.Say("No goal."),
            _ => AskForReview(),
            _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await CreateAsync(model);
        bench.Tools.Environment = Environment("dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Review.", Ct);
        await session.StartGoalAsync(Goal, Ct);

        Assert.Contains("check is offered only while a goal runs.", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("these have none: dotnet.build (not run), dotnet.test (not run). Nothing was run", Result(model, 3), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<SubagentSpawned>());
        Assert.Equal(2, events.OfType<OpProposed>().Count(static proposed => proposed.Kind is "check.refused"));
    }

    [Fact]
    public async Task A_second_review_of_a_goal_is_told_the_findings_that_stood_and_the_places_already_checked()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            _ => AskForReview(),
            _ => ModelScript.Say("Looking."),
            _ => ModelScript.Say("Still looking."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Lowering, "hello, ada!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        string first = string.Concat(model.Requests[1].Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.DoesNotContain("Earlier reviews of this goal", first, StringComparison.Ordinal);
        string second = string.Concat(model.Requests[4].Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.Contains("These findings stood. Check each first: report again any that still stands.\n- goal: \"shout('Ada') returns HELLO, ADA!\" - found command (" + ShoutCommand + "): \"hello, ada!\" - shout lowers the case", second, StringComparison.Ordinal);
        Assert.Contains("These places were already checked. After the findings above, look elsewhere.\n- goal: \"Export greet and shout from lib/greet.js\"", second, StringComparison.Ordinal);
        Assert.DoesNotContain("module.exports", second, StringComparison.Ordinal);
    }
}
