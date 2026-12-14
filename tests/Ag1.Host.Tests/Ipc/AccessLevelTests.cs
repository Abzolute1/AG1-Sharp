using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The access levels at the Host (2026-12-03): Standard is the default of a user who never chose, journaled once; a chat needs no
/// folder, no grant and no question; a folder the owner opens is granted without a question in Standard and with one in Locked
/// down; a session's level changes with <c>session.mode.set</c>, a looser one asked of the owner and refused to automation.
/// </summary>
public sealed class AccessLevelTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static string WriteScript => HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done."));

    [Fact]
    public async Task A_new_Host_is_in_standard_journaled_once_and_offers_the_three_levels()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();

        PolicyBody policy = await again.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody());

        Assert.Equal(SessionMode.Standard, policy.Mode);
        Assert.Equal(["standard", "full-access", "locked-down"], policy.Levels!, StringComparer.Ordinal);
        Assert.Equal(SessionMode.Standard, Assert.Single((await bench.EventsAsync()).OfType<PolicyModeChanged>()).Mode);
        Assert.Empty(owner.ControlQuestions);
    }

    [Fact]
    public async Task A_level_the_user_chose_is_kept_by_the_next_start()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();

        PolicyBody policy = await again.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody());

        Assert.Equal(SessionMode.Interactive, policy.Mode);
        Assert.Equal(2, (await bench.EventsAsync()).OfType<PolicyModeChanged>().Count());
    }

    [Fact]
    public async Task A_chat_with_no_folder_needs_no_grant_question_and_with_no_model_says_in_one_sentence_what_to_do()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Hello?");
        SessionInfoBody second = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());

        Assert.Empty(owner.ControlQuestions);
        Assert.Equal(session.WorkspaceId, second.WorkspaceId);
        Assert.Equal(bench.Options.HomeDirectory, (await bench.Grants.FindAsync(session.WorkspaceId, TestContext.Current.CancellationToken))!.RootPath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable.Value), (turn.Outcome, turn.ErrorCode));
        Assert.Contains("add a provider's key under Settings", turn.ErrorMessage, StringComparison.Ordinal);
        Assert.Single(turn.ErrorMessage!.Split(". ", StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task A_chat_with_no_folder_and_a_model_answers_and_edits_in_its_folder_without_a_question()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);

        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(Transcript: WriteScript));
        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Write it.");

        Assert.Equal((TurnOutcome.EndTurn, "Done."), (turn.Outcome, turn.FinalText));
        Assert.Empty(owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested));
        Assert.True(File.Exists(Path.Combine(bench.Options.HomeDirectory, "out.txt")));
    }

    [Fact]
    public async Task Opening_a_folder_asks_nothing_in_standard_and_asks_in_locked_down()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        WorkspaceInfoBody standard = await owner.GrantAsync(bench.NewDirectory("standard"));
        Assert.Empty(owner.ControlQuestions);
        Assert.Contains(owner.Events, static envelope => string.Equals(envelope.Method, UiMethods.WorkspaceGrantProgress, StringComparison.Ordinal));

        await owner.SetModeAsync("locked-down");
        int asked = owner.ControlQuestions.Count;
        WorkspaceInfoBody locked = await owner.GrantAsync(bench.NewDirectory("locked"));

        Assert.Equal(ApprovalSubjects.WorkspaceGrant, owner.ControlQuestions[asked].Subject);
        Assert.NotEqual(standard.WorkspaceId, locked.WorkspaceId);
    }

    [Fact]
    public async Task A_session_s_level_changes_from_its_next_action_a_looser_one_asking_the_owner_once()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, WriteScript));

        SessionInfoBody locked = await SetAsync(owner, session, "locked-down");
        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "Write it.");
        Assert.Empty(owner.ControlQuestions);
        Assert.Equal("locked-down", locked.Mode);
        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
        Assert.Single(owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested));

        SessionInfoBody full = await SetAsync(owner, session, "full-access");
        SessionListBody listed = await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        SessionInfoBody back = await SetAsync(owner, session, null);

        ApprovalRequestedBody question = Assert.Single(owner.ControlQuestions);
        Assert.Equal((ApprovalSubjects.SessionMode, "Access"), (question.Subject, question.Fields[0].Label));
        Assert.Contains("Full access", question.Fields[0].Value, StringComparison.Ordinal);
        Assert.Equal("full-access", full.Mode);
        Assert.Equal("full-access", Assert.Single(listed.Sessions).Mode);
        Assert.Null(back.Mode);
        Assert.Equal([SessionMode.Interactive, SessionMode.FullAccess, null], (await bench.EventsAsync()).OfType<SessionModeChanged>().Select(static changed => changed.Mode));
    }

    [Fact]
    public async Task An_automation_connection_may_lower_a_session_s_level_and_is_refused_a_higher_one()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        SessionInfoBody lowered = await SetAsync(automation, session, "locked-down");
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => SetAsync(automation, session, "full-access"));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => SetAsync(owner, session, "bypass"));

        Assert.Equal("locked-down", lowered.Mode);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Equal(ErrorCodes.TextMalformed.Value, unknown.Code);
        Assert.Single((await bench.EventsAsync()).OfType<SessionModeChanged>());
    }

    private static Task<SessionInfoBody> SetAsync(TestClient client, SessionInfoBody session, string? mode) =>
        client.CallAsync<SessionModeSetBody, SessionInfoBody>(AccessMethods.SessionModeSet, new SessionModeSetBody(session.SessionId, mode));
}
