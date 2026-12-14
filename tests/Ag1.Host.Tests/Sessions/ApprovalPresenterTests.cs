using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Host.Pipes;
using Ag1.Host.Sessions;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// An approval question survives a window that restarts (audit 2026-12-02, P7): two questions open at once are each answered as
/// themselves, an owner that attends is shown what is open, and the last owner's leaving denies only after the grace period.
/// </summary>
public sealed class ApprovalPresenterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_questions_open_at_once_are_each_answered_as_themselves()
    {
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), TimeProvider.System);
        await using var owned = new TestOwner();
        ClientConnection owner = owned.Connection;
        presenter.Attach(owner);
        ApprovalView child = View(1);
        ApprovalView parent = View(2);

        Task<ApprovalAnswer> first = presenter.PresentAsync(child, Ct).AsTask();
        Task<ApprovalAnswer> second = presenter.PresentAsync(parent, Ct).AsTask();
        Assert.True(presenter.TryAnswer(owner, new ApprovalAnswerBody(child.ApprovalId, child.ActionDigest, ApprovalDecision.Approve, [])));
        Assert.True(presenter.TryAnswer(owner, new ApprovalAnswerBody(parent.ApprovalId, parent.ActionDigest, ApprovalDecision.Deny)));

        Assert.Equal(ApprovalDecision.Approve, (await first.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
        Assert.Equal(ApprovalDecision.Deny, (await second.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
        Assert.False(presenter.IsAsking);
        Assert.Equal(2, (await owned.MethodsAsync()).Count(static method => string.Equals(method, UiMethods.ApprovalRequested, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_owner_that_attends_within_the_grace_period_is_shown_the_question_and_its_answer_counts()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), time);
        await using var left = new TestOwner();
        ClientConnection leaving = left.Connection;
        await using var back = new TestOwner();
        ClientConnection returning = back.Connection;
        presenter.Attach(leaving);
        ApprovalView view = View(3);
        Task<ApprovalAnswer> answer = presenter.PresentAsync(view, Ct).AsTask();

        presenter.Detach(leaving);
        time.Advance(RemoteApprovalPresenter.DetachGrace - TimeSpan.FromSeconds(1));
        Assert.False(answer.IsCompleted);
        Assert.True(presenter.IsOrphaned);
        presenter.Attach(returning);
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.False(answer.IsCompleted);
        Assert.Contains(UiMethods.ApprovalRequested, await back.MethodsAsync(), StringComparer.Ordinal);
        Assert.True(presenter.TryAnswer(returning, new ApprovalAnswerBody(view.ApprovalId, view.ActionDigest, ApprovalDecision.Approve, [])));
        Assert.Equal(ApprovalDecision.Approve, (await answer.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
    }

    [Fact]
    public async Task With_no_owner_back_within_the_grace_period_the_question_is_denied()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), time);
        await using var owned = new TestOwner();
        ClientConnection owner = owned.Connection;
        presenter.Attach(owner);
        ApprovalView view = View(4);
        Task<ApprovalAnswer> answer = presenter.PresentAsync(view, Ct).AsTask();

        presenter.Detach(owner);
        Assert.False(answer.IsCompleted);
        time.Advance(RemoteApprovalPresenter.DetachGrace);

        Assert.Equal(ApprovalDecision.Deny, (await answer.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
    }

    [Fact]
    public async Task A_question_asked_after_the_window_left_is_shown_to_an_owner_watching_the_Host()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        await using var left = new TestOwner();
        await using var watching = new TestOwner();
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), time, () => [watching.Connection]);
        presenter.Attach(left.Connection);
        presenter.Detach(left.Connection);
        ApprovalView view = View(5);

        Task<ApprovalAnswer> answer = presenter.PresentAsync(view, Ct).AsTask();
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.False(answer.IsCompleted);
        Assert.Contains(UiMethods.ApprovalRequested, await watching.MethodsAsync(), StringComparer.Ordinal);
        Assert.True(presenter.TryAnswer(watching.Connection, new ApprovalAnswerBody(view.ApprovalId, view.ActionDigest, ApprovalDecision.Approve, [])));
        Assert.Equal(ApprovalDecision.Approve, (await answer.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
    }

    [Fact]
    public async Task A_question_asked_after_the_window_left_waits_the_grace_period_for_an_owner_and_is_then_denied()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), time);
        await using var left = new TestOwner();
        presenter.Attach(left.Connection);
        presenter.Detach(left.Connection);

        Task<ApprovalAnswer> answer = presenter.PresentAsync(View(6), Ct).AsTask();
        time.Advance(RemoteApprovalPresenter.DetachGrace - TimeSpan.FromSeconds(1));
        bool waited = !answer.IsCompleted && presenter.IsOrphaned;
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.True(waited);
        Assert.Equal(ApprovalDecision.Deny, (await answer.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
    }

    [Fact]
    public async Task A_session_no_owner_ever_attended_is_denied_at_once_as_before()
    {
        await using var watching = new TestOwner();
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), new FakeTimeProvider(), () => [watching.Connection]);

        ApprovalAnswer answer = await presenter.PresentAsync(View(7), Ct);

        Assert.Equal(ApprovalDecision.Deny, answer.Decision);
        Assert.DoesNotContain(UiMethods.ApprovalRequested, await watching.MethodsAsync(), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_window_that_reconnects_and_subscribes_is_shown_the_open_question_and_approves_it()
    {
        // The turn is started by an automation connection, as a script would; the desktop attends as the owner and restarts while
        // the write waits. Before P7 its leaving denied the write at once, and the new window was never shown it.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient setup = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await setup.GrantAsync(bench.NewDirectory());

        // Locked down since the access levels of 2026-12-03: the write must wait for a question.
        await setup.SetModeAsync("locked-down");
        SessionInfoBody session = await setup.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "write", """{"path":"out.txt","content":"x","expectedSha256":"absent"}""")),
            ModelScript.Say("Done.")));
        await setup.DisposeAsync();
        TestClient window = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.OwnerRole);
        await window.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId));
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);
        Task asked = window.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true);
        Task<TurnResultBody> turn = script.PromptAsync(session.SessionId, "Write it.");
        await asked.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        await window.DisposeAsync();
        await using TestClient restarted = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.OwnerRole);
        Task askedAgain = restarted.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true);
        await restarted.SubscribeAsync();
        await askedAgain.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        ApprovalRequestedBody shown = restarted.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Single();
        ApprovalAnswerResultBody accepted = await restarted.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests()));
        TurnResultBody result = await turn.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        Assert.True(accepted.Accepted);
        Assert.Equal("Done.", result.FinalText);
        Assert.True(File.Exists(Path.Combine(workspace.RootPath, "out.txt")));
    }

    [Fact]
    public async Task A_plan_put_to_the_owner_waits_past_the_grace_period_for_an_owner_who_attends_later_and_answers_it_with_words()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), time);
        await using var left = new TestOwner();
        await using var later = new TestOwner();
        presenter.Attach(left.Connection);
        presenter.Detach(left.Connection);
        ApprovalView plan = View(7, AskReason.PlanAcceptance);
        ApprovalView write = View(8);

        Task<ApprovalAnswer> planned = presenter.PresentAsync(plan, Ct).AsTask();
        Task<ApprovalAnswer> written = presenter.PresentAsync(write, Ct).AsTask();
        time.Advance(RemoteApprovalPresenter.DetachGrace + TimeSpan.FromMinutes(5));

        // The write was denied when the grace period ended; the plan waits, and an owner who attends is shown it and says why not.
        Assert.Equal(ApprovalDecision.Deny, (await written.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Decision);
        Assert.False(planned.IsCompleted);
        presenter.Attach(later.Connection);
        Assert.Contains(UiMethods.ApprovalRequested, await later.MethodsAsync(), StringComparer.Ordinal);
        Assert.True(presenter.TryAnswer(later.Connection, new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, ApprovalDecision.Deny, Reason: "  Split S1 in two.  ")));
        ApprovalAnswer answered = await planned.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal((ApprovalDecision.Deny, "Split S1 in two."), (answered.Decision, answered.Reason));
    }

    [Fact]
    public async Task Words_reach_the_kernel_only_with_the_denial_of_a_plan()
    {
        var presenter = new RemoteApprovalPresenter(static _ => Task.FromResult(false), TimeProvider.System);
        await using var owned = new TestOwner();
        presenter.Attach(owned.Connection);
        ApprovalView write = View(9);
        ApprovalView plan = View(10, AskReason.PlanAcceptance);

        Task<ApprovalAnswer> written = presenter.PresentAsync(write, Ct).AsTask();
        Task<ApprovalAnswer> planned = presenter.PresentAsync(plan, Ct).AsTask();
        Assert.True(presenter.TryAnswer(owned.Connection, new ApprovalAnswerBody(write.ApprovalId, write.ActionDigest, ApprovalDecision.Deny, Reason: "No.")));
        Assert.True(presenter.TryAnswer(owned.Connection, new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, ApprovalDecision.Approve, [], Reason: "Fine.")));

        Assert.Null((await written.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Reason);
        Assert.Null((await planned.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Reason);
    }

    private static ApprovalView View(int id, AskReason reason = AskReason.ModeRequiresApproval) =>
        new(new ApprovalId((UInt128)id), Sha256Digest.Compute([(byte)id]), "write", ContainmentTier.Write, ToolEffect.WriteWorkspace, [], [reason], DateTimeOffset.UnixEpoch.AddYears(100), Tainted: false);

    /// <summary>An owner connection whose sent envelopes are kept in a stream; it reads nothing.</summary>
    private sealed class TestOwner : IAsyncDisposable
    {
        private readonly MemoryStream _sent = new();
        private readonly FrameChannel _channel;

        public TestOwner()
        {
            _channel = new FrameChannel(Stream.Null, _sent);
            Connection = new ClientConnection(_channel, new RoleDecision(IpcProtocol.OwnerRole, null), null!, new Ag1.Host.Events.EventHub(head: 0), null!, CancellationToken.None);
        }

        public ClientConnection Connection { get; }

        /// <summary>The methods of the envelopes the connection sent, in order.</summary>
        public async Task<List<string?>> MethodsAsync()
        {
            var methods = new List<string?>();
            using var stream = new MemoryStream(_sent.ToArray());
            while (await FrameCodec.ReadFrameAsync(stream, CancellationToken.None) is { } payload)
            {
                methods.Add(EnvelopeCodec.Decode(payload).Method);
            }

            return methods;
        }

        public async ValueTask DisposeAsync()
        {
            await Connection.DisposeAsync();
            await _channel.DisposeAsync();
            await _sent.DisposeAsync();
        }
    }
}
