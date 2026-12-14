using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The mode belongs to the session (design spec P3.5 batch 3, B-P3-07; plan revision 26): kept for its life;
/// a stricter one than the policy's never asks; a looser one asks the owner, for that session alone, and is refused
/// to an automation connection; the policy's own mode does not change.
/// </summary>
public sealed class SessionModeTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static string WriteScript => HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done."));

    [Fact]
    public async Task A_stricter_mode_asks_nothing_and_governs_the_session()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        TestClient owner = DenyingOperations(await bench.ConnectAsync());

        SessionInfoBody session = await CreateAsync(owner, workspace, "read-only");
        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write it.");

        Assert.Equal("read-only", session.Mode);
        Assert.Empty(owner.ControlQuestions);
        Assert.Equal((TurnOutcome.EndTurn, "ReadOnlyMode"), (result.Outcome, (await bench.EventsAsync()).OfType<OpDenied>().Single().Reason));
        Assert.Equal(SessionMode.Standard, (await owner.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody())).Mode);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Fact]
    public async Task A_looser_mode_asks_the_owner_for_that_session_alone_and_the_policys_mode_stays()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        TestClient owner = DenyingOperations(await bench.ConnectAsync());

        SessionInfoBody session = await CreateAsync(owner, workspace, "autonomous");
        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write it.");

        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.SessionMode, asked.Subject);
        Assert.Equal(["Mode", "Allows", "Workspace", "Session"], asked.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Equal(session.SessionId.ToString(), asked.Fields[3].Value);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        SessionCreated created = events.OfType<SessionCreated>().Single();
        Assert.Equal((SessionMode.Autonomous, asked.ApprovalId), (created.Mode, created.ModeApprovalId));
        Assert.Single(events.OfType<ApprovalControlConsumed>());
        Assert.Equal("autonomous", session.Mode);

        // The autonomous session writes without asking; the policy's own mode is still the default, Standard (2026-12-03).
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.True(File.Exists(Path.Combine(root, "out.txt")));
        Assert.Single(owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested));
        Assert.Equal(SessionMode.Standard, (await owner.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody())).Mode);
    }

    [Fact]
    public async Task An_automation_connection_is_refused_a_looser_mode_and_given_a_stricter_one()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => CreateAsync(automation, workspace, "autonomous"));
        SessionInfoBody stricter = await CreateAsync(automation, workspace, "read-only");

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Equal("read-only", stricter.Mode);
        Assert.Single((await bench.EventsAsync()).OfType<SessionCreated>());
    }

    [Fact]
    public async Task A_denied_looser_mode_creates_no_session()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, Domain.Authority.ApprovalDecision.Deny);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => CreateAsync(owner, workspace, "autonomous"));

        Assert.Equal(ErrorCodes.ActionDenied.Value, refused.Code);
        Assert.Empty((await bench.EventsAsync()).OfType<SessionCreated>());
    }

    [Fact]
    public async Task A_resumed_session_keeps_its_mode_and_the_list_shows_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await CreateAsync(owner, workspace, "autonomous");
        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();

        SessionInfoBody resumed = await again.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId));
        SessionListBody listed = await again.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());

        Assert.Equal("autonomous", resumed.Mode);
        Assert.Equal("autonomous", Assert.Single(listed.Sessions).Mode);
    }

    /// <summary>A person who denies every operation the session asks about, so that a mode that does not hold shows at once.</summary>
    private static TestClient DenyingOperations(TestClient client)
    {
        client.OnApproval = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, Domain.Authority.ApprovalDecision.Deny);
        return client;
    }

    private static Task<SessionInfoBody> CreateAsync(TestClient client, WorkspaceGrant workspace, string mode) =>
        client.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, WriteScript, mode));
}
