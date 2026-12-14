using System.Security.Cryptography;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// The Host's side of activating a <c>.ag1s/verify.json</c> verifier (design spec AC-4.08; plan revision 45,
/// design notes G8, R11 to R14), through the real Host, grant store and tool host: the
/// program is pinned inside a real toolchain grant; the owner attending the session is asked, as a host-control
/// question bound to the definition; the approval is spent with <c>goal.started</c>; the program is pinned again at the
/// session's later admissions, so the verifier runs under the goal; a program whose bytes change after the approval
/// leaves it inactive until a later goal is approved again; a denial, or nobody attending, leaves it out.
/// </summary>
public sealed class VerifierActivationTests
{
    private const string VerifyFile = """{"verifiers":[{"id":"lint","test":{"program":"lint.exe","arguments":["--all"]}}]}""";
    private const string Check = """{"kind":"test","verifier":"lint"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A program the container may run, harmless with any argument: it prints an error and exits.</summary>
    private static string Whoami => Path.Combine(Environment.SystemDirectory, "whoami.exe");

    /// <summary>Another program, so that the pinned name holds other bytes.</summary>
    private static string Hostname => Path.Combine(Environment.SystemDirectory, "HOSTNAME.EXE");

    [Fact]
    public async Task The_owner_attending_is_asked_the_approval_is_spent_with_the_goal_and_the_program_stays_pinned_at_later_admissions()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        (WorkspaceId workspace, string lint) = await PrepareAsync(bench, owner);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(
            ModelScript.Say("Started."),
            ModelScript.Call(("c1", "check", Check)),
            ModelScript.Say("Checked."),
            ModelScript.Call(("c2", "check", Check)),
            ModelScript.Say("Checked again.")));

        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Lint clean", Mode: GoalModes.Direct));

        // R12: one question, on the session's stream, showing the verifier, its program with its digest and its arguments.
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions, static asked => IsActivation(asked));
        Assert.Equal(session.SessionId, asked.SessionId);
        Assert.Equal(("Verifier", "lint.test"), (asked.Fields[0].Label, asked.Fields[0].Value));
        string digest = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(lint, Ct)));
        Assert.Contains(asked.Fields, field => Shows(field, "Program", $"{lint} (sha256 {digest})"));
        Assert.Contains(asked.Fields, static field => field is { Label: "Arguments", Value: "\"--all\"" });

        // R13: the approval is spent in the batch of the goal's start, which pins the verifier with that definition.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        int start = Index(events, static payload => payload is GoalStarted);
        ApprovalControlConsumed consumed = Assert.IsType<ApprovalControlConsumed>(events[start - 1]);
        PinnedVerifier pinned = Assert.Single(((GoalStarted)events[start]).Verifiers, static pinned => IsLint(pinned));
        Assert.Equal((asked.ApprovalId, OwnerDecisionDigest.Activate("lint.test", pinned.DefinitionDigest)), (consumed.ApprovalId, consumed.ActionDigest));

        // R11, R14: each later turn is a new admission; the Host pins lint.exe again, so the check runs under the goal.
        await owner.PromptAsync(session.SessionId, "lint it");
        await owner.PromptAsync(session.SessionId, "lint it again");

        VerificationRecorded[] receipts = [.. (await bench.EventsAsync()).OfType<VerificationRecorded>()];
        Assert.Equal(2, receipts.Length);
        Assert.All(receipts, static receipt => Assert.Equal("lint.test", receipt.VerifierId));
        Assert.Single(owner.ControlQuestions, static asked => IsActivation(asked));
    }

    [Fact]
    public async Task A_program_whose_bytes_change_after_the_approval_leaves_the_verifier_inactive_until_a_later_goal_is_approved_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        (WorkspaceId workspace, string lint) = await PrepareAsync(bench, owner);
        // Each goal turn that only answers is followed by the harness's (plan revision 171) until three bare answers in a row.
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(
            ModelScript.Say("Started."),
            ModelScript.Say("Waiting."),
            ModelScript.Say("Waiting."),
            ModelScript.Call(("c1", "check", Check)),
            ModelScript.Say("Refused."),
            ModelScript.Say("Waiting."),
            ModelScript.Say("Waiting."),
            ModelScript.Say("Waiting."),
            ModelScript.Say("Started again."),
            ModelScript.Say("Waiting."),
            ModelScript.Say("Waiting.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Lint clean", Mode: GoalModes.Direct));

        File.Copy(Hostname, lint, overwrite: true);
        await owner.PromptAsync(session.SessionId, "lint it");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<VerificationRecorded>());
        OpFailed refused = Assert.Single(events.OfType<OpFailed>());
        Assert.Equal(ErrorCodes.VerifierUnavailable.Value, refused.ErrorCode);

        // A later goal asks again, showing the program's new bytes, and pins the new definition.
        await owner.CallAsync<GoalCancelBody, EmptyBody>(UiMethods.GoalCancel, new GoalCancelBody(session.SessionId, "the program changed"));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Lint clean", Mode: GoalModes.Direct));

        ApprovalRequestedBody[] asked = [.. owner.ControlQuestions.Where(static asked => IsActivation(asked))];
        Assert.Equal(2, asked.Length);
        string changed = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(Hostname, Ct)));
        Assert.Contains(asked[1].Fields, field => Shows(field, "Program", $"{lint} (sha256 {changed})"));
        GoalStarted[] goals = [.. (await bench.EventsAsync()).OfType<GoalStarted>()];
        Assert.NotEqual(
            Assert.Single(goals[0].Verifiers, static pinned => IsLint(pinned)).DefinitionDigest,
            Assert.Single(goals[1].Verifiers, static pinned => IsLint(pinned)).DefinitionDigest);
    }

    [Fact]
    public async Task A_denied_activation_leaves_the_verifier_out_of_the_goal_and_a_session_nobody_attends_does_not_start_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        (WorkspaceId workspace, _) = await PrepareAsync(bench, owner);
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);
        SessionInfoBody denied = await owner.CreateSessionAsync(workspace, HostBench.Script(ModelScript.Say("Started.")));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionInfoBody unattended = await automation.CreateSessionAsync(workspace, HostBench.Script(ModelScript.Say("Started.")));

        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(denied.SessionId, "Lint clean", Mode: GoalModes.Direct));
        TurnResultBody refused = await automation.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(unattended.SessionId, "Lint clean", Mode: GoalModes.Direct));
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny, Unattended: true);
        SessionInfoBody nobodyAtIt = await owner.CreateSessionAsync(workspace, HostBench.Script(ModelScript.Say("Started.")));
        TurnResultBody unanswered = await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(nobodyAtIt.SessionId, "Lint clean", Mode: GoalModes.Direct));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Single(owner.ControlQuestions, asked => IsActivation(asked) && asked.SessionId == denied.SessionId);
        Assert.Empty(automation.ControlQuestions);
        ApprovalId[] activations = [.. events.OfType<ApprovalControlRequested>().Where(static requested => string.Equals(requested.Subject, ApprovalSubjects.VerifierActivate, StringComparison.Ordinal)).Select(static requested => requested.ApprovalId)];
        Assert.Equal(2, activations.Length);
        Assert.DoesNotContain(events.OfType<ApprovalControlConsumed>(), consumed => activations.Contains(consumed.ApprovalId));
        // The owner who was asked and declined gets the goal without the verifier; nobody attending the other session, its goal did not
        // start without it unseen (2026-12-12).
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.DoesNotContain(goal.Verifiers, static pinned => pinned.VerifierId.StartsWith("lint", StringComparison.Ordinal));
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.VerifierFileInvalid.Value), (refused.Outcome, refused.ErrorCode));
        Assert.Contains("nobody attends this session to be asked", refused.ErrorMessage, StringComparison.Ordinal);

        // A client with nobody at it denied the third: nobody decided, so that goal did not start either.
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.VerifierFileInvalid.Value), (unanswered.Outcome, unanswered.ErrorCode));
        Assert.Contains("the client attending this session has nobody at it to answer", unanswered.ErrorMessage, StringComparison.Ordinal);
    }

    /// <summary>A workspace that defines the verifier, and a real toolchain grant that holds its program.</summary>
    private static async Task<(WorkspaceId Workspace, string Lint)> PrepareAsync(HostBench bench, TestClient owner)
    {
        string root = bench.NewDirectory();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        Directory.CreateDirectory(Path.Combine(root, ".ag1s"));
        await File.WriteAllTextAsync(Path.Combine(root, ".ag1s", "verify.json"), VerifyFile, Ct);
        string toolchain = bench.NewDirectory("toolchain");
        string lint = Path.Combine(toolchain, "lint.exe");
        File.Copy(Whoami, lint);
        await bench.Grants.GrantToolchainAsync(workspace.WorkspaceId, toolchain, Ct);
        return (workspace.WorkspaceId, lint);
    }

    private static bool IsActivation(ApprovalRequestedBody asked) => string.Equals(asked.Subject, ApprovalSubjects.VerifierActivate, StringComparison.Ordinal);

    private static bool Shows(ApprovalFieldBody field, string label, string value) =>
        string.Equals(field.Label, label, StringComparison.Ordinal) && string.Equals(field.Value, value, StringComparison.Ordinal);

    private static bool IsLint(PinnedVerifier pinned) => string.Equals(pinned.VerifierId, "lint.test", StringComparison.Ordinal);

    private static int Index(IReadOnlyList<EventPayload> events, Func<EventPayload, bool> match) =>
        events.Select((payload, index) => (payload, index)).First(pair => match(pair.payload)).index;
}
