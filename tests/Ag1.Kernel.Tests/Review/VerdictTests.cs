using Ag1.Contracts.Events;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Reviewing;

/// <summary>
/// The verdict's quotes (2026-12-10): an entry that does not verify is answered with its exact reason and the reviewer is asked again; the
/// third call is final and what still does not verify is dropped, kept with its text and reason; a verdict without a finding passes only
/// when it checked enough.
/// </summary>
public sealed class VerdictTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] Unverified =
    [
        Entry("greet('Ada') returns Hello, Ada!", "goal", "Goodbye, Ada!", "command", GreetCommand, "greet says goodbye."),
        Entry("Export greet and shout", "goal", "module.exports = { greet, shout };", "lib/greet.js:1"),
        Entry("greet must answer within a millisecond", "goal", "function greet(name) {", "lib/greet.js:2"),
        Entry("the other module", "lib/other.js:1", "'use strict';", "lib/greet.js:1"),
        Entry("shout('Ada') returns HELLO, ADA!", "goal", "HELLO, ADA!", "command", "node -e \"shout()\""),
        Entry("greet", "goal", "'use strict';", "lib/greet.js:1"),
    ];

    [Fact]
    public async Task Entries_that_do_not_verify_are_answered_with_their_reasons_and_the_third_call_drops_them_on_the_record()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => Verdict([Unverified[0]], [.. EnoughChecked, ShoutChecked, .. Unverified[1..]]),
            _ => Verdict([Unverified[0]], [.. EnoughChecked, ShoutChecked, .. Unverified[1..]]),
            _ => Verdict([Unverified[0]], [.. EnoughChecked, ShoutChecked, .. Unverified[1..]]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        string answer = Result(model, 4);
        Assert.Contains("Not final (verdict call 1 of 3", answer, StringComparison.Ordinal);
        Assert.Contains("findings[1] (\"greet('Ada') returns Hello, Ada!\"): the output of '" + GreetCommand + "' did not contain the evidence's quote.", answer, StringComparison.Ordinal);
        Assert.Contains("checked[7] (\"Export greet and shout\"): the evidence's quote was not found within 3 lines of lib/greet.js:1.", answer, StringComparison.Ordinal);
        Assert.Contains("checked[8] (\"greet must answer within a millisecond\"): the requirement's quote is not in the goal's text.", answer, StringComparison.Ordinal);
        Assert.Contains("checked[9] (\"the other module\"): the file lib/other.js is not named by the goal", answer, StringComparison.Ordinal);
        Assert.Contains("checked[10] (\"shout('Ada') returns HELLO, ADA!\"): the command 'node -e \"shout()\"' was not run in this review", answer, StringComparison.Ordinal);
        Assert.Contains("checked[11] (\"greet\"): the requirement's quote is shorter than 8 characters", answer, StringComparison.Ordinal);
        Assert.Contains("Not final (verdict call 2 of 3", Result(model, 5), StringComparison.Ordinal);

        // The third call is final, though it repeats the second (a verdict sent again unchanged insists on it, and is no repetition to
        // stop): the six that never verified are dropped, and the review passes on what did, with the drops on the record.
        Assert.Equal(7, model.Requests.Count);
        Assert.Contains("\"review\":\"passed\"", Result(model, 6), StringComparison.Ordinal);
        Assert.Contains("\"dropped\":6", Result(model, 6), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        string record = await TextAsync(bench, Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => artifact.Selector is "review").Sha256);
        Assert.Contains("\"verdictCalls\":3", record, StringComparison.Ordinal);
        Assert.Contains("\"evidence\":\"Goodbye, Ada!\"", record, StringComparison.Ordinal);
        Assert.Contains("\"reason\":\"the requirement\\u0027s quote is not in the goal\\u0027s text\"", record, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_corrected_verdict_is_final_at_once_and_a_withdrawn_entry_is_not_kept()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => Verdict([Unverified[0]], [.. EnoughChecked, ShoutChecked, Unverified[1]]),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked, Entry("Export greet and shout", "goal", "module.exports = { greet, shout };", "lib/greet.js:5")]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Equal(6, model.Requests.Count);
        string result = Result(model, 5);
        Assert.Contains("\"review\":\"passed\"", result, StringComparison.Ordinal);
        Assert.Contains("\"checked\":7", result, StringComparison.Ordinal);
        Assert.Contains("\"dropped\":0", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_verdict_without_findings_that_checked_too_little_is_told_what_it_lacks_and_fails_as_not_enough()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => Verdict([], EnoughChecked.Take(2)),
            _ => Verdict([], EnoughChecked.Take(2)),
            _ => Verdict([], EnoughChecked.Take(3)),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        string answer = Result(model, 3);
        Assert.Contains("It lacks: 2 checked entries verified, and a pass needs at least 5; no verified entry quotes criterion 2 (\"shout('Ada') returns HELLO, ADA!\") with requirementAt goal.", answer, StringComparison.Ordinal);
        string result = Result(model, 5);
        Assert.Contains("\"review\":\"failed\"", result, StringComparison.Ordinal);
        Assert.Contains("\"reason\":\"the review did not check enough to pass: 3 checked entries verified", result, StringComparison.Ordinal);
        Assert.Contains("\"checked\":3", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reviewer_that_ends_without_a_verdict_is_reminded_once_and_then_the_review_fails()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => ModelScript.Say("It looks fine to me."),
            _ => ModelScript.Say("Still fine."),
            _ => ModelScript.Say("Noted."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Contains("Call verdict now", string.Concat(model.Requests[2].Messages.OfType<Contracts.Model.UserMessage>().Select(static message => message.Text)), StringComparison.Ordinal);
        string result = Result(model, 3);
        Assert.Contains("\"review\":\"failed\"", result, StringComparison.Ordinal);
        Assert.Contains("the review ended without a verdict: it ended its answer without calling verdict, also after a reminder", result, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.StartsWith("the review ended without a verdict", Assert.Single(events.OfType<SubagentFailed>()).Reason, StringComparison.Ordinal);
        Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => artifact.Selector is "review");
    }
}
