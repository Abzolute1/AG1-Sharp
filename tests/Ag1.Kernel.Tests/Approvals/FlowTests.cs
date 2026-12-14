using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Approvals;

/// <summary>
/// Design spec AC-3.05, SI-08: an approval authorises one operation, once, before it expires, and only while
/// the workspace and the policy are what they were when it was asked for.
/// </summary>
public sealed class FlowTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<KernelBench> BenchAsync() => KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done."));

    private static string LastToolResult(KernelBench bench) => bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;

    [Fact]
    public async Task An_approved_action_runs_once_and_its_approval_cannot_be_used_again()
    {
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ApprovalConsumed consumed = Assert.Single(events.OfType<ApprovalConsumed>());
        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal((TurnOutcome.EndTurn, "new\n"), (result.Outcome, bench.Tools.Files["out.txt"]));
        Assert.Equal((consumed.ApprovalId, consumed.ActionDigest, "write", AskReason.ModeRequiresApproval), (view.ApprovalId, view.ActionDigest, view.Tool, Assert.Single(view.Reasons)));
        Assert.Equal(new OpAuthorized(consumed.OperationId, AuthorizationBasis.Approval, consumed.ApprovalId), events.OfType<OpAuthorized>().Last());

        AuthorityException second = await Assert.ThrowsAsync<AuthorityException>(() => bench.AppendToSessionAsync(session.SessionId, consumed));
        Assert.Equal(ErrorCodes.ApprovalAlreadyConsumed, second.Code);
        Assert.Single(bench.Tools.Calls, static call => !KernelBench.IsPreview(call));
    }

    [Fact]
    public async Task The_approver_is_shown_the_whole_action_and_its_diff()
    {
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("write it", Ct);

        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(["Path", "Expected state", "Diff"], view.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Equal("out.txt", view.Fields[0].Value);
        Assert.Contains("+new\n", view.Fields[2].Value, StringComparison.Ordinal);
        Assert.Equal((Domain.Containment.ContainmentTier.Write, ToolEffect.WriteWorkspace, false), (view.Tier, view.Effect, view.Tainted));
        Assert.Equal(bench.Journal.Clock.GetUtcNow() + ApprovalMachine.RequestTimeToLive, view.ExpiresUtc);
    }

    [Fact]
    public async Task An_approval_that_does_not_show_every_field_displayed_in_full_approves_nothing()
    {
        // §7.10 rule 1, SI-09, AC-3.06; revision 19 (S-P3-42): the Host enforces it, not only the client.
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.ApproveWithoutDisplaying();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Equal("NotFullyDisplayed", events.OfType<OpDenied>().Single().Reason);
        Assert.Empty(events.OfType<ApprovalGranted>());
        Assert.Empty(events.OfType<ApprovalConsumed>());
    }

    [Fact]
    public async Task A_denied_action_does_not_run_and_the_model_is_told_only_that_it_was_denied()
    {
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Equal("UserDenied", events.OfType<OpDenied>().Single().Reason);
        Assert.Single(events.OfType<ApprovalDenied>());
        Assert.Empty(events.OfType<OpStarted>().Skip(1));
        Assert.Contains("error: Policy (AG1-POL-001): The user said no, so it did not run. Do not try it in another form: say what you wanted to do and why, and go on with what is allowed.", LastToolResult(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_action_denied_by_a_client_with_nobody_at_it_is_recorded_so_and_the_model_is_not_told_a_user_said_no()
    {
        // 2026-12-11: the same events as a user's denial, with the reason code Unattended, and words that are true.
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.Then(static (view, _) => ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Deny, Unattended: true)));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Equal("Unattended", events.OfType<OpDenied>().Single().Reason);
        Assert.Single(events.OfType<ApprovalDenied>());
        string told = LastToolResult(bench);
        Assert.Contains("error: Policy (AG1-POL-001): Nobody is at the terminal to approve this; the run is unattended, so it was not run. Trying again will not help; go on with what runs unasked, and say what is left.", told, StringComparison.Ordinal);
        Assert.DoesNotContain("user", told, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_answer_given_601_seconds_after_the_request_is_too_late()
    {
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.Approve(before: _ =>
        {
            bench.Journal.Clock.Advance(TimeSpan.FromSeconds(601));
            return Task.CompletedTask;
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Single(events.OfType<ApprovalExpired>());
        Assert.Single(events.OfType<OpExpired>());
        Assert.Empty(events.OfType<ApprovalGranted>());
        Assert.Contains("error: Policy (AG1-AUT-012): The user did not answer the request for approval in time, so the action did not run.", LastToolResult(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_nobody_answers_expires_by_itself_after_600_seconds()
    {
        await using KernelBench bench = await BenchAsync();
        bench.Presenter.NeverAnswer(before: _ =>
        {
            bench.Journal.Clock.Advance(ApprovalMachine.RequestTimeToLive);
            return Task.CompletedTask;
        });
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Single(events.OfType<ApprovalExpired>());
        Assert.Single(events.OfType<OpExpired>());
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
    }

    [Fact]
    public async Task A_grant_that_is_31_seconds_old_when_it_is_to_be_used_has_expired()
    {
        await using KernelBench bench = await BenchAsync();
        bench.WrapWriter = writer => new InterceptingWriter(writer, batch =>
        {
            if (batch.Events.Any(static one => string.Equals(one.Type, EventTypes.ApprovalGranted, StringComparison.Ordinal)))
            {
                bench.Journal.Clock.Advance(TimeSpan.FromSeconds(31));
            }

            return Task.CompletedTask;
        });
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<ApprovalGranted>());
        Assert.Single(events.OfType<ApprovalExpired>());
        Assert.Single(events.OfType<OpExpired>());
        Assert.Empty(events.OfType<ApprovalConsumed>());
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
    }

    [Fact]
    public async Task A_workspace_mutation_between_request_and_answer_voids_the_approval()
    {
        await using KernelBench bench = await BenchAsync();
        SessionActor session = await bench.StartSessionAsync();
        bench.Presenter.Approve(before: _ => bench.AppendToSessionAsync(session.SessionId, new SessionWorkspaceMutated()));

        await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(VoidReason.WorkspaceMutated, events.OfType<ApprovalVoided>().Single().Reason);
        Assert.Equal(VoidReason.WorkspaceMutated, events.OfType<OpVoided>().Single().Reason);
        Assert.Empty(events.OfType<ApprovalConsumed>());
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Contains("error: Policy (AG1-AUT-015): The approval could no longer be used: the workspace changed while the user was asked, so the action did not run.", LastToolResult(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_policy_change_while_the_question_is_shown_withdraws_it_and_voids_the_approval_at_once()
    {
        // AC-3.05 through the real path (revision 19, S-P3-24): the policy itself changes while nobody answers,
        // and the running turn is told so, outside its mailbox.
        await using KernelBench bench = await BenchAsync();
        SessionActor session = await bench.StartSessionAsync();
        var voided = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Presenter.NeverAnswer(before: async _ =>
        {
            await bench.SetModeAsync(SessionMode.ReadOnly);
            Ag1.Domain.Policy.PolicyDocument changed = (await Ag1.Kernel.Sessions.PolicyReader.LoadAsync(bench.Reader, Ct)).Item1;
            voided.TrySetResult(await session.PolicyChangedAsync(changed));
        });

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(1, await voided.Task);
        Assert.Equal(VoidReason.PolicyChanged, events.OfType<ApprovalVoided>().Single().Reason);
        Assert.Equal(VoidReason.PolicyChanged, events.OfType<OpVoided>().Single().Reason);
        Assert.Single(events.OfType<SessionPolicyChanged>());
        Assert.Empty(events.OfType<ApprovalGranted>());
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
    }

    [Fact]
    public async Task For_the_rest_of_the_turn_a_tightened_policy_counts_at_once()
    {
        // Revision 19 (S-P3-24): each decision takes the stricter of the admitted policy and the current one. The
        // turn is admitted autonomous, where the write would run; before the model's first answer the policy
        // becomes read-only, so the write is refused without anyone being asked.
        await using KernelBench bench = await BenchAsync();
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor? session = null;
        bench.ModelOverride = new BeforeEachRequest(bench.Model, async () =>
        {
            await bench.SetModeAsync(SessionMode.ReadOnly);
            await session!.PolicyChangedAsync((await Ag1.Kernel.Sessions.PolicyReader.LoadAsync(bench.Reader, Ct)).Item1);
        });
        session = await bench.StartSessionAsync();

        await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal(nameof(Ag1.Domain.Policy.DenyReason.ReadOnlyMode), events.OfType<OpDenied>().Single().Reason);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
    }

    /// <summary>A model that runs <paramref name="before"/> once, before its first request is answered.</summary>
    private sealed class BeforeEachRequest(Ag1.Domain.Ports.IModelProvider<ModelRequest, ModelEvent> inner, Func<Task> before) : Ag1.Domain.Ports.IModelProvider<ModelRequest, ModelEvent>
    {
        private int _requests;

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _requests) == 1)
            {
                await before();
            }

            await foreach (ModelEvent streamed in inner.StreamAsync(request, profile, cancellationToken))
            {
                yield return streamed;
            }
        }
    }

    [Fact]
    public async Task A_session_whose_turn_is_not_running_voids_nothing_when_the_policy_changes()
    {
        await using KernelBench bench = await BenchAsync();
        SessionActor session = await bench.StartSessionAsync();
        await bench.SetModeAsync(SessionMode.ReadOnly);
        (Ag1.Domain.Policy.PolicyDocument changed, _) = await Ag1.Kernel.Sessions.PolicyReader.LoadAsync(bench.Reader, Ct);

        Assert.Equal(0, await session.PolicyChangedAsync(changed));
    }

    [Fact]
    public async Task Cancelling_while_the_user_is_being_asked_withdraws_the_question_and_cancels_the_operation()
    {
        await using KernelBench bench = await BenchAsync();
        SessionActor session = await bench.StartSessionAsync();
        bench.Presenter.NeverAnswer(before: _ =>
        {
            session.CancelTurn();
            return Task.CompletedTask;
        });

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<ApprovalRequested>().Single().OperationId;
        Assert.Equal(TurnOutcome.Cancelled, result.Outcome);
        Assert.Equal(VoidReason.OperationCancelled, events.OfType<ApprovalVoided>().Single().Reason);
        Assert.Equal(new OpCancelled(operation, EffectCertainty.None), events.OfType<OpCancelled>().Single());
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
    }
}
