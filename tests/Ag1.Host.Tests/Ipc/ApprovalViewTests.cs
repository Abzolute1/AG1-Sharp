using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// What an owner is told of a waiting request (plan revision 83, design notes C28): a tainted session's request
/// names the sources its <c>session.tainted</c> events recorded, and the session lists as needing approval while it waits.
/// </summary>
public sealed class ApprovalViewTests
{
    [Fact]
    public async Task A_tainted_sessions_request_names_its_sources_and_the_session_needs_approval_while_it_waits()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        // The command is approved; the write waits, so that the session can be seen needing approval.
        owner.OnApproval = static shown => string.Equals(shown.Tool, "shell", StringComparison.Ordinal) ? new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests()) : null;
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());

        // Locked down since the access levels of 2026-12-03: the write must wait for a question.
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Write-Output tainted"}""")),
            ModelScript.Call(("c2", "write", """{"path":"out.txt","content":"x","expectedSha256":"absent"}""")),
            ModelScript.Say("Done.")));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        Task asked = owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static shown => string.Equals(shown.Tool, "write", StringComparison.Ordinal));
        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Run it, then write.");
        await asked.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        ApprovalRequestedBody shown = owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Last(static request => string.Equals(request.Tool, "write", StringComparison.Ordinal));
        SessionListBody waiting = await automation.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Deny));
        await turn.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        SessionListBody after = await automation.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());

        string[] recorded = [.. (await bench.EventsAsync()).OfType<SessionTainted>().Select(static tainted => tainted.Source).Distinct(StringComparer.Ordinal)];
        Assert.NotEmpty(recorded);
        Assert.True(shown.Tainted);
        Assert.Equal(recorded, shown.TaintSources!);
        Assert.Equal(SessionRunStates.NeedsApproval, Assert.Single(waiting.Sessions).Run);
        Assert.Equal(SessionRunStates.Idle, Assert.Single(after.Sessions).Run);
    }
}
