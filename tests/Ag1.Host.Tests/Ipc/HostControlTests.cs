using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Host-control actions ask the owner who requested them, through the Host (design spec P3.5 batch 3,
/// S-P3-28, SI-11): <c>workspace.grant</c>, <c>workspace.revoke</c> and <c>policy.set</c> are shown in full,
/// digest-bound, single-use and expiring, and applied only with the approval spent in the journal with the change.
/// </summary>
public sealed class HostControlTests
{
    [Fact]
    public async Task A_grant_asks_the_owner_who_requested_it_and_spends_the_approval_with_the_grant()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();

        WorkspaceInfoBody granted = await owner.GrantAsync(root);

        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal((ApprovalSubjects.WorkspaceGrant, ToolEffect.HostControl), (asked.Subject, asked.Effect));
        Assert.Null(asked.SessionId);
        Assert.Null(asked.Tier);
        Assert.Equal(["Directory", "Identity", "Access"], asked.Fields.Select(static field => field.Label), StringComparer.Ordinal);

        // C41: the folder's identity, which the Host reads, is a detail; what the owner is asked about is not.
        Assert.Equal([null, true, null], asked.Fields.Select(static field => field.Detail));
        Assert.Equal(root, asked.Fields[0].Value);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        ApprovalControlRequested requested = events.OfType<ApprovalControlRequested>().Single(one => one.ApprovalId == asked.ApprovalId);
        Assert.Equal((asked.ApprovalId, asked.ActionDigest), (requested.ApprovalId, requested.ActionDigest));
        int consumed = events.ToList().FindIndex(one => one is ApprovalControlConsumed spent && spent.ApprovalId == asked.ApprovalId);
        Assert.IsType<WorkspaceGranted>(events[consumed + 1]);
        Assert.Equal(granted.WorkspaceId, Assert.Single(await bench.Grants.ListAsync(TestContext.Current.CancellationToken)).WorkspaceId);
        Assert.Equal("answered", Assert.Single(owner.EventsOf<ApprovalClosedBody>(UiMethods.ApprovalClosed)).Reason);
    }

    [Fact]
    public async Task A_denied_grant_changes_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        TestClient owner = await bench.ConnectAsync();
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.GrantAsync(bench.NewDirectory()));

        Assert.Equal(ErrorCodes.ActionDenied.Value, refused.Code);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Single(events.OfType<ApprovalDenied>());
        Assert.Empty(events.OfType<WorkspaceGranted>());
        Assert.Empty(await bench.Grants.ListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_approval_that_did_not_show_every_field_or_carries_another_digest_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        TestClient owner = await bench.ConnectAsync();
        // Under the owner's "Approval cards: Full" (2026-12-13); Small, the default, accepts a truthful part of the fields.
        _ = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Full));
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, [.. asked.DisplayDigests().Skip(1)]);
        HostCallException partly = await Assert.ThrowsAsync<HostCallException>(() => owner.GrantAsync(bench.NewDirectory("first")));

        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, Domain.Primitives.Sha256Digest.Compute("another"u8), ApprovalDecision.Approve, asked.DisplayDigests());
        HostCallException other = await Assert.ThrowsAsync<HostCallException>(() => owner.GrantAsync(bench.NewDirectory("second")));

        Assert.Equal((ErrorCodes.ActionDenied.Value, ErrorCodes.ActionDenied.Value), (partly.Code, other.Code));
        Assert.All(await owner.Answers, static answer => Assert.False(answer.Accepted));
        Assert.Empty((await bench.EventsAsync()).OfType<WorkspaceGranted>());
    }

    [Fact]
    public async Task Only_the_connection_that_asked_can_answer_its_question()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        TestClient asker = await bench.ConnectAsync();
        TestClient other = await bench.ConnectAsync();
        asker.OnControlQuestion = static _ => null;

        Task<WorkspaceInfoBody> grant = asker.GrantAsync(bench.NewDirectory());
        await asker.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true, grant);
        ApprovalRequestedBody asked = Assert.Single(asker.ControlQuestions);
        var answer = new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests());
        ApprovalAnswerResultBody fromOther = await other.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer);
        ApprovalAnswerResultBody fromAsker = await asker.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer);
        await grant;

        Assert.Equal((false, true), (fromOther.Accepted, fromAsker.Accepted));
        Assert.Empty(other.ControlQuestions);
    }

    [Fact]
    public async Task A_directory_swapped_between_the_question_and_the_grant_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        string root = bench.NewDirectory("shown");
        TestClient owner = await bench.ConnectAsync();
        owner.OnControlQuestion = asked =>
        {
            // Another directory takes the shown one's place while the owner reads the question.
            Directory.Move(root, root + "-moved");
            Directory.CreateDirectory(root);
            return new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests());
        };

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.GrantAsync(root));

        Assert.Equal(ErrorCodes.ApprovalStale.Value, refused.Code);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<WorkspaceGranted>());
        Assert.Single(events.OfType<ApprovalControlConsumed>()); // the change to Locked down's own, and none for the grant
        Assert.Equal(VoidReason.WorkspaceMutated, events.OfType<ApprovalVoided>().Single().Reason);
    }

    [Fact]
    public async Task A_revoke_asks_and_spends_its_approval_before_the_entries_are_removed()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();

        await owner.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(workspace.WorkspaceId));

        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.WorkspaceRevoke, asked.Subject);
        Assert.Equal([workspace.WorkspaceId.ToString(), root], asked.Fields.Take(2).Select(static field => field.Value), StringComparer.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.True(IndexOf<ApprovalControlConsumed>(events) < IndexOf<WorkspaceRevoked>(events));
        Assert.Empty(await bench.Grants.ListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_policy_change_is_asked_in_full_and_written_as_one_batch_and_one_that_alters_nothing_asks_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        // The default is Standard since 2026-12-03, journaled when the Host started: setting it again changes nothing.
        PolicyBody unchanged = await owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("standard"));
        Assert.Empty(owner.ControlQuestions);
        Assert.Equal(0, unchanged.Voided);

        PolicyBody changed = await owner.CallAsync<PolicySetBody, PolicyBody>(
            UiMethods.PolicySet,
            new PolicySetBody("autonomous", AddEgress: [new PolicyEgressBody("example.com", 443, "https")]));

        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.PolicySet, asked.Subject);
        Assert.Equal(["Mode", "Egress added", "Revision", "Waiting approvals"], asked.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Equal("from standard to autonomous", asked.Fields[0].Value);
        Assert.Equal("https://example.com", asked.Fields[1].Value);
        Assert.Equal(SessionMode.Autonomous, changed.Mode);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        int consumed = IndexOf<ApprovalControlConsumed>(events);
        Assert.IsType<PolicyModeChanged>(events[consumed + 1]);
        Assert.IsType<PolicyEgressAdded>(events[consumed + 2]);
    }

    [Fact]
    public async Task A_policy_change_voids_a_host_control_question_asked_under_the_policy_before_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        TestClient asker = await bench.ConnectAsync();
        TestClient other = await bench.ConnectAsync();
        asker.OnControlQuestion = static _ => null;

        Task<WorkspaceInfoBody> grant = asker.GrantAsync(bench.NewDirectory());
        await asker.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true, grant);
        PolicyBody changed = await other.SetModeAsync("read-only");
        Assert.Equal(1, changed.Voided);
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => grant);

        Assert.Equal(ErrorCodes.ApprovalStale.Value, refused.Code);
        Assert.Equal(VoidReason.PolicyChanged, (await bench.EventsAsync()).OfType<ApprovalVoided>().Single().Reason);
        Assert.Equal("policyChanged", Assert.Single(asker.EventsOf<ApprovalClosedBody>(UiMethods.ApprovalClosed)).Reason);
    }

    [Fact]
    public async Task An_answer_that_comes_after_the_question_expired_changes_nothing()
    {
        var time = new ShiftedTime();
        await using HostBench bench = await HostBench.StartAsync(time: time);
        TestClient owner = await bench.ConnectAsync();
        owner.OnControlQuestion = asked =>
        {
            time.Advance(TimeSpan.FromSeconds(601));
            return new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests());
        };

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.SetModeAsync("autonomous"));

        Assert.Equal(ErrorCodes.ApprovalExpired.Value, refused.Code);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Single(events.OfType<ApprovalExpired>());
        Assert.DoesNotContain(events.OfType<PolicyModeChanged>(), static changed => changed.Mode == SessionMode.Autonomous);
    }

    [Fact]
    public async Task When_the_owner_who_was_asked_leaves_the_change_is_denied()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient watcher = await bench.ConnectAsync();
        await watcher.SubscribeAsync();
        TestClient asker = await bench.ConnectAsync();
        asker.OnControlQuestion = static _ => null;

        Task<PolicyBody> change = asker.SetModeAsync("autonomous");
        await asker.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true, change);
        await asker.DisposeAsync();
        await watcher.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static stored => string.Equals(stored.Type, EventTypes.ApprovalDenied, StringComparison.Ordinal));

        await Assert.ThrowsAnyAsync<Exception>(() => change);
        Assert.DoesNotContain((await bench.EventsAsync()).OfType<PolicyModeChanged>(), static changed => changed.Mode == SessionMode.Autonomous);
    }

    private static int IndexOf<T>(IReadOnlyList<EventPayload> events)
        where T : EventPayload
    {
        for (int index = 0; index < events.Count; index++)
        {
            if (events[index] is T)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Makes the default level Locked down, as the owner would; the bench's own client approves the question.</summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
    }
}
