using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The user's answer to a goal's review (design spec P4.4 contract 10; plan revision 46,
/// design notes T3, R6, R7): the owner is shown the review the harness computed, the
/// model's summary labelled as its own, and asked with the digest bound to the stored review; an approval is spent
/// with the answer in one batch; a denial changes nothing; a returned goal is continued by the next turn.
/// </summary>
public sealed class ReviewAnswerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Tidy the notes", [], GoalMode.Direct);

    [Fact]
    public async Task An_accepted_review_shows_the_harness_view_is_bound_to_the_stored_review_and_completes_the_goal()
    {
        var model = new ReactiveModel(_ => Complete([], "I fixed it."), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        Configure(bench, model);
        bench.Tools.Files["notes.txt"] = "plain";
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Direct, Ct);
        var owner = new Owner(bench, session.SessionId);

        (GoalId goal, GoalPhase phase) = await session.AnswerReviewAsync(accept: true, owner.AskAsync, Ct);

        OwnerQuestion asked = Assert.Single(owner.Asked);
        JournalEvent stored = await StoredReviewAsync(bench);
        Assert.Equal(ApprovalSubjects.GoalReview, asked.Subject);
        Assert.Equal(OwnerDecisionDigest.Review(goal, accept: true, stored.PayloadSha256), asked.ActionDigest);
        Assert.Equal(
            ["Decision", "Goal", "Why it needs your review", "Verifiers", "Source revision", "Changed paths", GoalReviews.SummaryLabel],
            asked.Fields.Select(static field => field.Label),
            StringComparer.Ordinal);
        Assert.Equal(
            ["accept: the goal is completed", TypedId.Format(goal) + ": Tidy the notes", "no verifier: nothing checked the work", "none pinned: nothing checked the work", "none", "I fixed it."],
            asked.Fields.Where(static field => !string.Equals(field.Label, "Source revision", StringComparison.Ordinal)).Select(static field => field.Value),
            StringComparer.Ordinal);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(new ApprovalControlConsumed(owner.Granted!.ApprovalId, asked.ActionDigest), events[^2]);
        Assert.Equal(new GoalReviewAccepted(goal), events[^1]);
        Assert.Equal(GoalPhase.Completed, phase);
    }

    [Fact]
    public async Task A_goal_under_review_says_so_and_a_returned_goal_is_told_at_the_next_turn_to_complete_it_again()
    {
        var model = new ReactiveModel(
            _ => Complete([], "Done."),
            _ => ModelScript.Say("Waiting."),
            _ => ModelScript.Say("Still waiting."),
            _ => ModelScript.Say("Back to work."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        Configure(bench, model);
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Direct, Ct);
        await session.PromptAsync("anything?", Ct);
        var owner = new Owner(bench, session.SessionId);

        (GoalId goal, GoalPhase phase) = await session.AnswerReviewAsync(accept: false, owner.AskAsync, Ct);
        await session.PromptAsync("go on", Ct);

        Assert.Equal("return: the goal goes back to the work, and the model continues it", Assert.Single(owner.Asked).Fields[0].Value);
        Assert.Equal(OwnerDecisionDigest.Review(goal, accept: false, (await StoredReviewAsync(bench)).PayloadSha256), owner.Asked[0].ActionDigest);
        Assert.Equal(GoalPhase.Executing, phase);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalReviewReturned>());
        Assert.Contains("[review_required]", Tail(model, 2), StringComparison.Ordinal);
        Assert.Contains("your completion waits for the user's review", Tail(model, 2), StringComparison.Ordinal);
        Assert.Contains("[executing]", Tail(model, 3), StringComparison.Ordinal);
        Assert.Contains("the user reviewed your completion and returned the goal to the work", Tail(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_denial_changes_nothing_and_a_session_without_a_review_asks_nobody()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Started."), _ => Complete([]), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        Configure(bench, model);
        SessionActor session = await bench.StartSessionAsync();
        var owner = new Owner(bench, session.SessionId);

        string none = (await Assert.ThrowsAsync<Ag1Exception>(() => session.AnswerReviewAsync(true, owner.AskAsync, Ct))).Code.Value;
        await session.StartGoalAsync(Direct, Ct);
        string executing = (await Assert.ThrowsAsync<Ag1Exception>(() => session.AnswerReviewAsync(true, owner.AskAsync, Ct))).Message;
        Assert.Empty(owner.Asked);
        await session.PromptAsync("complete it", Ct);
        int before = (await bench.EventsAsync(session.SessionId)).Count;

        var denied = new Ag1Exception(ErrorCodes.ActionDenied, "The owner denied it.");
        Assert.Same(denied, await Assert.ThrowsAsync<Ag1Exception>(() => session.AnswerReviewAsync(true, (_, _) => Task.FromException<ControlConsumption>(denied), Ct)));

        Assert.Equal(ErrorCodes.GoalPhaseInvalid.Value, none);
        Assert.Contains("is executing; only a goal that waits for your review is accepted or returned", executing, StringComparison.Ordinal);
        Assert.Equal(before, (await bench.EventsAsync(session.SessionId)).Count);
        (_, GoalPhase phase) = await session.AnswerReviewAsync(true, owner.AskAsync, Ct);
        Assert.Equal(GoalPhase.Completed, phase);
    }

    [Fact]
    public async Task Each_pinned_verifier_is_shown_with_its_latest_receipt_of_the_goal()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ => Check("test"),
            requests =>
            {
                bench.Tools.Files["src/App.cs"] = "edited outside the goal";
                return Complete([Receipts(requests)[0], Receipts(requests)[2]]);
            },
            _ => ModelScript.Say("Drifted."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Direct, Ct);
        var owner = new Owner(bench, session.SessionId);

        await session.AnswerReviewAsync(true, owner.AskAsync, Ct);

        VerificationRecorded[] receipts = [.. (await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>()];
        IReadOnlyList<ApprovalField> fields = Assert.Single(owner.Asked).Fields;
        Assert.Equal($"dotnet.build: passed ({TypedId.Format(receipts[0].ReceiptId)})\ndotnet.test: passed ({TypedId.Format(receipts[2].ReceiptId)})", fields[3].Value);
        Assert.Equal("the sources changed during or after the checks it cites", fields[2].Value);
    }

    [Fact]
    public async Task A_returned_goal_is_told_so_until_it_commits_again()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            requests =>
            {
                bench.Tools.Files["src/App.cs"] = "edited outside the goal";
                return Complete(Receipts(requests));
            },
            _ => ModelScript.Say("Drifted."),
            _ => Check("build"),
            _ => Complete([]),
            _ => ModelScript.Say("Rejected."),
            _ => ModelScript.Say("Next."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Direct, Ct);
        await session.AnswerReviewAsync(false, new Owner(bench, session.SessionId).AskAsync, Ct);

        await session.PromptAsync("again", Ct);
        await session.PromptAsync("next", Ct);

        Assert.Equal(CommitRejection.VerifierUnmet, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalCommitRejected>()).Reason);
        const string Returned = "the user reviewed your completion and returned the goal to the work";
        Assert.Contains(Returned, Tail(model, 4), StringComparison.Ordinal);
        Assert.DoesNotContain(Returned, Tail(model, 7), StringComparison.Ordinal);
        Assert.Contains("[executing]", Tail(model, 7), StringComparison.Ordinal);
    }

    private static string Tail(ReactiveModel model, int request) => model.Requests[request].Messages.OfType<TailMessage>().Last().Text;

    private static async Task<JournalEvent> StoredReviewAsync(KernelBench bench) =>
        (await bench.Reader.ReadAsync(new Seq(1), 4_096, Ct)).Single(static stored => string.Equals(stored.Type, EventTypes.GoalReviewRequired, StringComparison.Ordinal));

    /// <summary>An owner who approves every question, journaling it and the grant as the Host does.</summary>
    private sealed class Owner(KernelBench bench, SessionId session)
    {
        public List<OwnerQuestion> Asked { get; } = [];

        public ControlConsumption? Granted { get; private set; }

        public async Task<ControlConsumption> AskAsync(OwnerQuestion question, CancellationToken _)
        {
            Asked.Add(question);
            var id = ApprovalId.New(bench.Journal.Ids);
            await bench.AppendToSessionAsync(session, new ApprovalControlRequested(id, question.Subject, question.ActionDigest, question.PolicyRevision), new ApprovalGranted(id));
            Granted = new ControlConsumption(id, question.ActionDigest);
            return Granted;
        }
    }
}
