using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Host.Pipes;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Design spec AC-3.20, §7.5 connection roles: what only an owner may do, what an automation connection gets
/// instead, who is believed to be an owner, and that an answer counts only if it is still good when it is applied.
/// </summary>
public sealed class RolesTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static string WriteScript => HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done."));

    [Fact]
    public async Task An_automation_connection_is_refused_what_only_an_owner_may_do()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        var workspace = new WorkspaceRefBody(new WorkspaceId(7));
        var answer = new ApprovalAnswerBody(new ApprovalId(7), Sha256Digest.Compute("x"u8), ApprovalDecision.Approve);

        string[] codes =
        [
            await RefusedAsync(() => automation.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer)),
            await RefusedAsync(() => automation.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", "canary-0123456789"u8.ToArray()))),
            await RefusedAsync(() => automation.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, new SecretRefBody("provider", "anthropic"))),
            await RefusedAsync(() => automation.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("autonomous"))),
            await RefusedAsync(() => automation.CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(bench.NewDirectory()))),
            await RefusedAsync(() => automation.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, workspace)),
            await RefusedAsync(() => automation.CallAsync<EmptyBody, EmptyBody>(UiMethods.HostStop, new EmptyBody())),
        ];

        Assert.All(codes, static code => Assert.Equal(ErrorCodes.RoleNotPermitted.Value, code));
        Assert.Equal(IpcProtocol.AutomationRole, (await automation.StatusAsync()).Role);
        Assert.Equal(SessionMode.Standard, (await automation.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody())).Mode);
    }

    [Fact]
    public async Task For_an_automation_connection_an_action_that_would_ask_is_denied()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionInfoBody session = await automation.CreateSessionAsync(workspace.WorkspaceId, WriteScript);

        TurnResultBody result = await automation.PromptAsync(session.SessionId, "Write it.");

        // An owner is connected, but it does not attend this session: nobody is asked.
        Assert.Equal((TurnOutcome.EndTurn, true), (result.Outcome, result.BlockedOnApproval));
        Assert.Equal(nameof(DenyReason.Headless), (await bench.EventsAsync()).OfType<OpDenied>().Single().Reason);
        Assert.Empty(owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested));
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_client_that_is_not_the_installed_executable_is_an_automation_client_whatever_it_asks_offline_or_not(bool offline)
    {
        // Revision 19 (S-P3-36, S-P3-43): offline makes no client an owner. This test output holds no ag1s.exe.
        using var verifier = new InstalledClientVerifier(AppContext.BaseDirectory, ProbeToolchainPath, ConsoleCheck);
        await using HostBench bench = await HostBench.StartAsync(verifier, offline: offline);

        TestClient claimsOwner = await bench.ConnectAsync(IpcProtocol.OwnerRole);

        Assert.False(verifier.HoldsInstalledClient);
        Assert.Equal(IpcProtocol.AutomationRole, (await claimsOwner.StatusAsync()).Role);
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => claimsOwner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("autonomous")));
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Contains("because the client is not the installed ag1s.exe or ag1s-desktop.exe beside the Host", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_installed_client_in_the_Hosts_session_is_an_owner_exactly_when_its_console_has_a_window_and_a_copy_never(bool sameFile)
    {
        // The installation's ag1s.exe is a hard link to this very test process's image, so the Host holds and
        // recognises the client that connects (revision 19, S-P3-43); the folder is the test's own.
        string installation = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"owner-{Environment.ProcessId}")).FullName;
        try
        {
            if (sameFile)
            {
                HardLink(Path.Combine(installation, "ag1s.exe"), Environment.ProcessPath!);
            }
            else
            {
                // The same bytes, another file: not the installed client.
                File.Copy(Environment.ProcessPath!, Path.Combine(installation, "ag1s.exe"));
            }

            bool hasWindow = Ag1.Security.Windows.Ipc.ConsoleWindowCheck.InHelper(ProbeToolchainPath, ConsoleCheck, Environment.ProcessId, TimeSpan.FromSeconds(10));
            using var verifier = new InstalledClientVerifier(installation, ProbeToolchainPath, ConsoleCheck);
            await using HostBench bench = await HostBench.StartAsync(verifier);

            TestClient client = await bench.ConnectAsync(IpcProtocol.OwnerRole);

            Assert.True(verifier.HoldsInstalledClient);
            if (!sameFile)
            {
                HostCallException notInstalled = await Assert.ThrowsAsync<HostCallException>(() => client.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("autonomous")));
                Assert.EndsWith("because the client is not the installed ag1s.exe or ag1s-desktop.exe beside the Host.", notInstalled.Message, StringComparison.Ordinal);
            }
            else if (hasWindow)
            {
                Assert.Equal(IpcProtocol.OwnerRole, (await client.StatusAsync()).Role);
            }
            else
            {
                // Conditions 1 to 4 hold: only the console is named.
                HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => client.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("autonomous")));
                Assert.EndsWith("because the client's console has no window.", refused.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    [Fact]
    public async Task An_approval_without_the_report_that_every_field_was_displayed_is_not_taken_and_approves_nothing()
    {
        // Revision 19 (S-P3-42): the Host compares the report with the fields it sent.
        await using HostBench bench = await HostBench.StartAsync();
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.ApproveEverything().GrantAsync(root);
        // Under the owner's "Approval cards: Full" (2026-12-13); Small, the default, accepts a truthful part of the fields.
        _ = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Full));
        owner.OnApproval = static shown => new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, [.. shown.DisplayDigests().Skip(1)]);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, WriteScript);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write it.");

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal("NotFullyDisplayed", (await bench.EventsAsync()).OfType<OpDenied>().Single().Reason);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Fact]
    public async Task An_answer_that_is_no_longer_good_when_it_is_applied_approves_nothing()
    {
        var time = new ShiftedTime();
        await using HostBench bench = await HostBench.StartAsync(time: time);
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = shown =>
        {
            // The answer is given at once, but by the Host's clock ten minutes and a second have passed.
            time.Advance(TimeSpan.FromSeconds(601));
            return new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests());
        };
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, WriteScript);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write it.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Single(events.OfType<ApprovalExpired>());
        Assert.Single(events.OfType<OpExpired>());
        Assert.Empty(events.OfType<ApprovalConsumed>());
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Fact]
    public async Task An_answer_that_carries_another_actions_digest_is_not_accepted_and_nothing_runs()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static shown => new ApprovalAnswerBody(shown.ApprovalId, Sha256Digest.Compute("another action"u8), ApprovalDecision.Approve, shown.DisplayDigests());
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, WriteScript);

        await owner.PromptAsync(session.SessionId, "Write it.");

        Assert.False(Assert.Single(await owner.Answers).Accepted);
        Assert.Equal("AnswerDigestMismatch", (await bench.EventsAsync()).OfType<OpDenied>().Single().Reason);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Fact]
    public async Task When_the_owner_who_was_asked_leaves_the_answer_is_no()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        TestClient prompter = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionInfoBody session = await prompter.CreateSessionAsync(workspace.WorkspaceId, WriteScript);
        await owner.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId));

        Task<TurnResultBody> turn = prompter.PromptAsync(session.SessionId, "Write it.");
        await owner.WaitForAsync(static envelope => string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal), turn);
        await owner.DisposeAsync();
        TurnResultBody result = await turn;

        Assert.Equal((TurnOutcome.EndTurn, false), (result.Outcome, result.BlockedOnApproval));
        Assert.Equal("UserDenied", (await bench.EventsAsync()).OfType<OpDenied>().Single().Reason);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
    }

    [Fact]
    public async Task Every_method_this_build_names_is_offered_and_an_unknown_method_ends_the_connection()
    {
        // Since C39 nothing is unavailable: a background task's stop is offered, and a malformed task id is refused as such.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        Assert.Empty(UiMethods.NotYetAvailable);
        string malformed = await RefusedAsync(() => owner.CallAsync<WorkStopBody, WorkStopResultBody>(UiMethods.WorkStop, new WorkStopBody(new SessionId(0x5e), WorkKinds.Task, "job-1")));
        string unknown = await RefusedAsync(() => owner.CallAsync<EmptyBody, EmptyBody>("no.such.method", new EmptyBody()));
        HostCallException closed = await Assert.ThrowsAsync<HostCallException>(() => owner.StatusAsync());

        Assert.Equal((ErrorCodes.IdMalformed.Value, ErrorCodes.UnknownKindOrMethod.Value, string.Empty), (malformed, unknown, closed.Code));
    }

    /// <summary>The native probe, which runs the same console helper as <c>ag1s-host --console-check</c>.</summary>
    private static string ProbeToolchainPath => Ag1.Security.Windows.Tests.Support.ProbeToolchain.ProbePath;

    private const string ConsoleCheck = "console-check --pid";

    private static async Task<string> RefusedAsync(Func<Task> call) => (await Assert.ThrowsAsync<HostCallException>(call)).Code;

    private static void HardLink(string link, string target)
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/H", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /H failed: {process.StandardError.ReadToEnd()}");
    }

    /// <summary>
    /// Makes the default level Locked down, as the owner would (2026-12-03): each test that calls it is about a question an operation
    /// raises, which Standard does not raise for a write in the folder. The bench's own client approves the change.
    /// </summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
    }
}
