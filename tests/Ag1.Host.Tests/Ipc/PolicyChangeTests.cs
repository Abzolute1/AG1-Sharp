using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.StateMachines;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// A policy change voids every waiting approval at once (design spec §7.6, AC-3.05, EX-B4; revision 19,
/// S-P3-24): the question a running turn shows is withdrawn with the reason, its approval and operation are voided,
/// and <c>policy.set</c> answers only once that is journaled, with the count.
/// </summary>
public sealed class PolicyChangeTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    [Fact]
    public async Task A_policy_change_by_another_owner_withdraws_the_waiting_question_and_voids_its_approval()
    {
        await using HostBench bench = await HostBench.StartAsync();

        // Locked down since the access levels of 2026-12-03: the write must wait for a question.
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient asker = await bench.ConnectAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        asker.OnApproval = static _ => null; // the person does not answer
        TestClient other = await bench.ConnectAsync();
        SessionInfoBody session = await asker.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done.")));

        Task<TurnResultBody> turn = asker.PromptAsync(session.SessionId, "Write it.");
        await asker.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true, turn);
        PolicyBody changed = await other.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("read-only"));
        TurnResultBody result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(1, changed.Voided);
        Assert.Equal(VoidReason.PolicyChanged, events.OfType<ApprovalVoided>().Single().Reason);
        Assert.Equal(VoidReason.PolicyChanged, events.OfType<OpVoided>().Single().Reason);
        // The only approvals granted are the policy changes' own questions, which owners answered.
        Assert.Equal(events.OfType<ApprovalControlRequested>().Select(static asked => asked.ApprovalId), events.OfType<ApprovalGranted>().Select(static granted => granted.ApprovalId));
        Assert.Equal("policyChanged", Assert.Single(asker.EventsOf<ApprovalClosedBody>(UiMethods.ApprovalClosed)).Reason);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Fact]
    public async Task A_policy_change_with_no_turn_running_voids_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        PolicyBody changed = await owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("read-only"));
        PolicyBody unchanged = await owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("read-only"));

        Assert.Equal((0, 0), (changed.Voided, unchanged.Voided));
    }

    /// <summary>Makes the default level Locked down, as the owner would; the bench's own client approves the change.</summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
    }
}
