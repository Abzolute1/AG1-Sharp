using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Reviewing;

/// <summary>
/// The independent review of a goal's work (2026-12-10), asked for with <c>check</c> of kind review: a reviewer of the same model in a
/// session of its own, with the reading tools in the read-only tier and <c>verdict</c>; its findings and its checked entries verified by
/// quote; its verdict the check's result and an artifact of the check; its conversation never the session's.
/// </summary>
public sealed class ReviewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_review_that_checked_enough_passes_in_a_session_of_its_own_and_the_session_sees_only_its_verdict()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => Call("read", """{"path":"lib/greet.js"}"""),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        SubagentSpawned spawned = Assert.Single(events.OfType<SubagentSpawned>());
        Assert.Equal((SubagentRoles.Review, SubagentProfile.Explore), (spawned.Role, spawned.Profile));
        Assert.Equal(events.OfType<OpProposed>().Single(static proposed => proposed.Kind is "check").OperationId, spawned.OperationId);
        Assert.StartsWith("The review passed", Assert.Single(events.OfType<SubagentCompleted>()).Summary, StringComparison.Ordinal);
        ArtifactRecorded shared = Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => artifact.Selector is "review");
        Assert.Equal(("check", spawned.OperationId), (shared.Tool, shared.OperationId!.Value));

        string result = Result(model, 5);
        Assert.Contains("\"review\":\"passed\"", result, StringComparison.Ordinal);
        Assert.Contains("\"checked\":6", result, StringComparison.Ordinal);

        // The reviewer is told the goal and nothing of the session; it is offered the reading tools and verdict, and runs read-only.
        ModelRequest first = model.Requests[1];
        string opening = string.Concat(first.Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.Contains(Objective, opening, StringComparison.Ordinal);
        Assert.Contains("2. shout('Ada') returns HELLO, ADA!", opening, StringComparison.Ordinal);
        Assert.Contains("do not run the test suite again", opening, StringComparison.Ordinal);
        Assert.Equal(["read", "grep", "find", "ls", "shell", "verdict"], first.Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        Assert.All(bench.Tools.ToolCalls, static call => Assert.Equal(ContainmentTier.ReadOnly, call.Tier));

        // Each quote of a file was checked by a read of the reviewer's own session, never of the goal's.
        IReadOnlyList<EventPayload> child = await bench.EventsAsync(spawned.ChildSessionId);
        Assert.Contains(child.OfType<OpProposed>(), static proposed => proposed.Kind is "verdict.read");
        Assert.DoesNotContain(events.OfType<OpProposed>(), static proposed => proposed.Kind is "verdict.read" or "verdict" or "shell" or "read");

        // The session's next request carries the check's result, and none of the reviewer's conversation.
        string after = string.Concat(model.Requests[5].Messages.Select(static message => message.ToString()));
        Assert.DoesNotContain("node -e", after, StringComparison.Ordinal);
        Assert.DoesNotContain("do not run the test suite again", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_finding_whose_quotes_verify_stands_fails_the_review_and_is_shown_to_the_session()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunShout(),
            _ => Verdict([Lowered], [EnoughChecked[1]]),
            _ => ModelScript.Say("I will fix it."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Lowering, "hello, ada!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.StartsWith("The review failed: 1 finding of the review stands", Assert.Single(events.OfType<SubagentCompleted>()).Summary, StringComparison.Ordinal);
        string result = Result(model, 3);
        Assert.Contains("\"review\":\"failed\"", result, StringComparison.Ordinal);
        Assert.Contains("shout lowers the case of the greeting instead of raising it.", result, StringComparison.Ordinal);
        Assert.Equal(4, model.Requests.Count);
    }
}
