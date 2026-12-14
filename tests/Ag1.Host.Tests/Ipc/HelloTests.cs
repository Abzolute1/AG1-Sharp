using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Host.Control;
using Ag1.Host.Tests.Support;
using Ag1.Journal;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// AC-6.08 (P6.4 contract 6; plan revision 92, design notes C36). With the policy's Windows Hello setting
/// on, an Approve of an operation at T4 or with the <c>HostControl</c> effect, and of every host-control question, comes only
/// with <c>helloVerified</c>. Without it the Host refuses the answer with <c>AG1-AUT-016</c> and does not take it, so the
/// question stays open; a deny always goes through; turning the setting off needs Windows Hello too. The default catalog has
/// no T4 tool, so the operation's rule is tested on the gate both answer paths share; a host-control question goes through
/// a real Host.
/// </summary>
public sealed class HelloTests
{
    // Each call the Host answers only after a question is bounded, so that a Host that never answers fails here instead of
    // holding the run (found by C36's mutation run, whose broken projection left a call waiting).
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ContainmentTier.HostControl, ToolEffect.Execute, true)]
    [InlineData(ContainmentTier.Write, ToolEffect.HostControl, true)]
    [InlineData(ContainmentTier.Write, ToolEffect.Execute, false)]
    [InlineData(ContainmentTier.ReadOnly, ToolEffect.Read, false)]
    public void Windows_Hello_guards_an_operation_outside_containment_or_of_host_control_and_no_other(ContainmentTier tier, ToolEffect effect, bool guarded)
    {
        var view = new ApprovalView(new ApprovalId(7), Sha256Digest.Compute("a"u8), "shell", tier, effect, [], [AskReason.HostControl], DateTimeOffset.UnixEpoch, Tainted: false);

        Assert.Equal(guarded, HelloGate.Guards(view));
        Assert.Equal(guarded ? true : null, HelloGate.Mark(UiMessages.ToBody(view), HelloGate.Guards(view)).HelloRequired);
    }

    [Fact]
    public void A_T4_approve_without_Windows_Hello_is_refused_and_a_deny_or_a_verified_approve_is_not()
    {
        var id = new ApprovalId(8);
        Sha256Digest digest = Sha256Digest.Compute("t4"u8);

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => HelloGate.Require(required: true, new ApprovalAnswerBody(id, digest, ApprovalDecision.Approve)));
        Ag1Exception unverified = Assert.Throws<Ag1Exception>(() => HelloGate.Require(required: true, new ApprovalAnswerBody(id, digest, ApprovalDecision.Approve, HelloVerified: false)));
        HelloGate.Require(required: true, new ApprovalAnswerBody(id, digest, ApprovalDecision.Deny));
        HelloGate.Require(required: true, new ApprovalAnswerBody(id, digest, ApprovalDecision.Approve, HelloVerified: true));
        HelloGate.Require(required: false, new ApprovalAnswerBody(id, digest, ApprovalDecision.Approve));

        Assert.Equal((ErrorCodes.HelloRequired, ErrorCodes.HelloRequired), (refused.Code, unverified.Code));
    }

    [Theory]
    [InlineData(ContainmentTier.HostControl, true)]
    [InlineData(ContainmentTier.Write, false)]
    public async Task A_sessions_T4_question_is_marked_and_approved_only_with_Windows_Hello_and_one_in_containment_is_not(ContainmentTier tier, bool guarded)
    {
        await using var sent = new MemoryStream();
        await using var channel = new FrameChannel(Stream.Null, sent);
        await using var connection = new Ag1.Host.Pipes.ClientConnection(channel, new Ag1.Host.Pipes.RoleDecision(IpcProtocol.OwnerRole, null), null!, new Ag1.Host.Events.EventHub(head: 0), null!, Ct);
        var presenter = new Ag1.Host.Sessions.RemoteApprovalPresenter(static _ => Task.FromResult(true), TimeProvider.System);
        presenter.Bind(new SessionId(0x7e));
        presenter.Attach(connection);
        var view = new ApprovalView(new ApprovalId(9), Sha256Digest.Compute("t4"u8), "shell", tier, ToolEffect.Execute, [], [AskReason.ModeRequiresApproval], DateTimeOffset.UnixEpoch.AddYears(100), Tainted: false);

        Task<ApprovalAnswer> asked = presenter.PresentAsync(view, Ct).AsTask();
        // The question is open before PresentAsync first waits: the policy's answer here is already complete.
        Assert.True(presenter.IsAsking);
        var plain = new ApprovalAnswerBody(view.ApprovalId, view.ActionDigest, ApprovalDecision.Approve, []);
        if (guarded)
        {
            Ag1Exception refused = Assert.Throws<Ag1Exception>(() => presenter.TryAnswer(connection, plain));
            Assert.Equal(ErrorCodes.HelloRequired, refused.Code);
            Assert.False(asked.IsCompleted);
        }

        Assert.True(presenter.TryAnswer(connection, guarded ? plain with { HelloVerified = true } : plain));
        Assert.Equal(ApprovalDecision.Approve, (await asked.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Decision);
        Assert.Equal(guarded, System.Text.Encoding.UTF8.GetString(sent.ToArray()).Contains("\"helloRequired\":true", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_the_setting_on_a_grant_needs_Windows_Hello_and_turning_it_off_needs_it_too()
    {
        await using HostBench bench = await HostBench.StartAsync();

        // Locked down since the access levels of 2026-12-03: the grant must be asked about for Windows Hello to be needed.
        await LockDownAsync(bench);
        TestClient owner = await bench.ConnectAsync();

        // Turned on: asked as every policy change is, before Windows Hello is required.
        PolicyBody on = await owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody(HelloRequired: true));
        Assert.True(on.HelloRequired);
        Assert.Null(Assert.Single(owner.ControlQuestions).HelloRequired);
        Assert.Contains(Assert.Single(owner.ControlQuestions).Fields, static field => string.Equals(field.Label, "Windows Hello", StringComparison.Ordinal));
        Assert.True((await owner.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody())).HelloRequired);

        // A grant: the question says so, an Approve without Windows Hello is refused and not taken, and one with it is.
        owner.OnControlQuestion = static _ => null;
        var seen = owner.ControlQuestions.Select(static asked => asked.ApprovalId).ToHashSet();
        Task<WorkspaceInfoBody> granting = owner.GrantAsync(bench.NewDirectory());
        ApprovalRequestedBody grant = await QuestionAsync(owner, ApprovalSubjects.WorkspaceGrant, seen);
        string refused = await RefusedAsync(() => owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, Approve(grant, verified: null)));
        Assert.False(granting.IsCompleted);
        ApprovalAnswerResultBody taken = await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, Approve(grant, verified: true));
        WorkspaceInfoBody granted = await granting.WaitAsync(Bound, Ct);

        Assert.Equal((true, ErrorCodes.HelloRequired.Value, true), (grant.HelloRequired, refused, taken.Accepted));
        Assert.EndsWith("workspace", granted.RootPath.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

        // Turned off: the question needs Windows Hello as well.
        Task<PolicyBody> turningOff = owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody(HelloRequired: false));
        ApprovalRequestedBody off = await QuestionAsync(owner, ApprovalSubjects.PolicySet, seen);
        string offRefused = await RefusedAsync(() => owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, Approve(off, verified: null)));
        await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, Approve(off, verified: true));
        PolicyBody offBody = await turningOff.WaitAsync(Bound, Ct);

        Assert.Equal((true, ErrorCodes.HelloRequired.Value, (bool?)null), (off.HelloRequired, offRefused, offBody.HelloRequired));
        Assert.Equal([true, false], (await bench.EventsAsync()).OfType<PolicyHelloChanged>().Select(static changed => changed.Required));

        // Off again: a deny never needed it, and neither does an Approve now.
        Task<WorkspaceInfoBody> second = owner.GrantAsync(bench.NewDirectory("second"));
        ApprovalRequestedBody plain = await QuestionAsync(owner, ApprovalSubjects.WorkspaceGrant, seen);
        Assert.Null(plain.HelloRequired);
        await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, Approve(plain, verified: null));
        await second.WaitAsync(Bound, Ct);

        await bench.StopAsync();
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, Ct);
        Assert.True(verified.IsValid, verified.Detail);
    }

    private static ApprovalAnswerBody Approve(ApprovalRequestedBody asked, bool? verified) =>
        new(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests(), verified);

    /// <summary>The next host-control question about <paramref name="subject"/>: one this client had not been asked before the call.</summary>
    private static async Task<ApprovalRequestedBody> QuestionAsync(TestClient owner, string subject, HashSet<ApprovalId> seen)
    {
        await owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, asked => string.Equals(asked.Subject, subject, StringComparison.Ordinal) && !seen.Contains(asked.ApprovalId)).WaitAsync(Bound, Ct);
        ApprovalRequestedBody found = owner.ControlQuestions.Last(asked => string.Equals(asked.Subject, subject, StringComparison.Ordinal) && !seen.Contains(asked.ApprovalId));
        seen.Add(found.ApprovalId);
        return found;
    }

    private static async Task<string> RefusedAsync(Func<Task> call) => (await Assert.ThrowsAsync<HostCallException>(call)).Code;

    /// <summary>Makes the default level Locked down, as the owner would; the bench's own client approves the change.</summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
    }
}
