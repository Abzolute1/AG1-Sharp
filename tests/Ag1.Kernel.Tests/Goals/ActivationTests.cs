using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Kernel.Verification;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// Activating <c>.ag1s/verify.json</c> verifiers at a goal's start (design spec P4.4 contract 8; plan revision 45,
/// design notes G8, R11 to R15): the Host pins their programs; the owner is asked about each,
/// bound to its definition; an approval is spent in the <c>goal.started</c> batch that pins it, and the verifier then
/// runs under the goal as pinned; a denial, no answer or no owner leaves it out.
/// </summary>
public sealed class ActivationTests
{
    private const string File = """{"verifiers":[{"id":"lint","test":{"program":"lint.exe","arguments":["--all"]}}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Lint clean", [], GoalMode.Direct);

    [Fact]
    public async Task An_approved_verifier_is_pinned_in_the_batch_that_spends_its_approval_and_runs_under_the_goal_as_pinned()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test","verifier":"lint"}"""), _ => ModelScript.Say("Linted."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files[".ag1s/verify.json"] = File;
        bench.Tools.Toolchain["lint.exe"] = Pin("lint.exe");
        var owner = new Owner(bench, approve: true);
        bench.Decisions = owner;
        SessionActor session = await bench.StartSessionAsync();
        owner.Session = session.SessionId;

        await session.StartGoalAsync(Direct, Ct);

        // The program was pinned, then the owner was asked about exactly its definition.
        Assert.Equal(["lint.exe"], bench.Tools.PinRequests, StringComparer.Ordinal);
        (string verifier, Sha256Digest definition, IReadOnlyList<ApprovalField> fields) = Assert.Single(owner.Asked);
        Assert.Equal("lint.test", verifier);
        Assert.Equal(("Verifier", "lint.test"), (fields[0].Label, fields[0].Value));
        Assert.Contains(fields, static field => field is { Label: "Arguments", Value: "\"--all\"" });

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        int start = Index(events, static payload => payload is GoalStarted);
        Assert.Equal(new ApprovalControlConsumed(owner.Granted!.ApprovalId, OwnerDecisionDigest.Activate("lint.test", definition)), events[start - 1]);
        GoalStarted started = (GoalStarted)events[start];
        PinnedVerifier lint = Assert.Single(started.Verifiers, static pinned => pinned.VerifierId is "lint.test");
        Assert.Equal(("lint", VerifierKind.Test, definition), (lint.Profile, lint.Kind, lint.DefinitionDigest));

        // The goal's configuration covers the activated verifier too: not the digest of the built-in ones and the file alone.
        VerifierSet builtIn = VerifierSet.Resolve(Detected("App.csproj"), bench.Tools.Environment);
        Assert.NotEqual(VerifierSet.ConfigDigestOf(builtIn.Definitions, Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(File))), started.VerifierConfigDigest);

        // Under the goal the approved verifier runs, with its pinned program, and its receipt passes.
        ToolHostCall ran = Assert.Single(bench.Tools.ToolCalls);
        Assert.Contains("\"program\":\"lint.exe\"", System.Text.Encoding.UTF8.GetString(ran.ArgsCanonical.Span), StringComparison.Ordinal);
        VerificationRecorded receipt = Assert.Single(events.OfType<VerificationRecorded>());
        Assert.Equal(("lint.test", VerificationStatus.Passed, started.VerifierConfigDigest), (receipt.VerifierId, receipt.Status, receipt.VerifierConfigDigest));
    }

    [Fact]
    public async Task A_denied_verifier_is_left_out_of_the_goal_and_does_not_run_under_it()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test","verifier":"lint"}"""), _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files[".ag1s/verify.json"] = File;
        bench.Tools.Toolchain["lint.exe"] = Pin("lint.exe");
        var owner = new Owner(bench, approve: false);
        bench.Decisions = owner;
        SessionActor session = await bench.StartSessionAsync();
        owner.Session = session.SessionId;

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(owner.Asked);
        Assert.Empty(events.OfType<ApprovalControlConsumed>());
        Assert.DoesNotContain(Assert.Single(events.OfType<GoalStarted>()).Verifiers, static pinned => pinned.VerifierId.StartsWith("lint", StringComparison.Ordinal));
        Assert.Empty(bench.Tools.ToolCalls);
        Assert.Equal(ErrorCodes.VerifierUnavailable.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Contains("The verifier lint is defined by .ag1s/verify.json and awaits the owner's approval of its definition", Result(model, 1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_no_owner_or_no_pinnable_program_nobody_is_asked_and_the_goal_starts_with_its_built_in_verifiers()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("One."), _ => ModelScript.Say("Two."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files[".ag1s/verify.json"] = File;
        SessionActor session = await bench.StartSessionAsync();

        // No owner decisions at all; then an owner, but lint.exe is in no granted toolchain.
        await session.StartGoalAsync(Direct, Ct);
        await session.CancelGoalAsync(null, Ct);
        var owner = new Owner(bench, approve: true) { Session = session.SessionId };
        bench.Decisions = owner;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.StartGoalAsync(Direct, Ct);

        Assert.Empty(owner.Asked);
        Assert.All(
            (await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>(),
            static started => Assert.Equal(["dotnet.build", "dotnet.test"], started.Verifiers.Select(static pinned => pinned.VerifierId), StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_goal_whose_verify_file_nobody_attending_can_be_asked_about_does_not_start_and_says_why()
    {
        // The handoff's open point of 10.48: the owner's .ag1s/verify.json was offered at a goal's start and silently not pinned when
        // nobody attended the session, so the goal ran without the acceptance check the owner wrote. It fails closed now.
        var model = new ReactiveModel(_ => ModelScript.Say("Started."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files[".ag1s/verify.json"] = File;
        bench.Tools.Toolchain["lint.exe"] = Pin("lint.exe");
        SessionActor session = await bench.StartSessionAsync();

        // No owner decisions at all; then decisions whose session nobody attends.
        TurnResult none = await session.StartGoalAsync(Direct, Ct);
        var away = new Owner(bench, approve: true) { Session = session.SessionId, Attended = false };
        bench.Decisions = away;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        TurnResult unattended = await reopened.StartGoalAsync(Direct, Ct);

        Assert.All([none, unattended], static refused =>
        {
            Assert.Equal((TurnOutcome.Failed, ErrorCodes.VerifierFileInvalid), (refused.Outcome, refused.Error));
            Assert.Contains("The goal did not start: .ag1s/verify.json defines lint.test, which run only once the owner approves them, and nobody attends this session to be asked.", refused.ErrorMessage, StringComparison.Ordinal);
        });
        Assert.Empty(away.Asked);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
    }

    [Fact]
    public async Task An_activated_verifier_whose_definition_changes_under_the_goal_no_longer_runs()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Started."), _ => Call("check", """{"kind":"test","verifier":"lint"}"""), _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files[".ag1s/verify.json"] = File;
        bench.Tools.Toolchain["lint.exe"] = Pin("lint.exe");
        var owner = new Owner(bench, approve: true);
        bench.Decisions = owner;
        SessionActor session = await bench.StartSessionAsync();
        owner.Session = session.SessionId;
        await session.StartGoalAsync(Direct, Ct);

        bench.Tools.Files[".ag1s/verify.json"] = File.Replace("--all", "--some", StringComparison.Ordinal);
        await session.PromptAsync("lint it", Ct);

        Assert.Empty(bench.Tools.ToolCalls);
        Assert.Contains("The verifier lint.test has changed since goal", Result(model, 2), StringComparison.Ordinal);
    }

    private static InterpreterIdentity Pin(string program) => ScriptedToolHost.Pinned(VerifierSet.ProgramPrefix + program, "C:/toolchains/" + program);

    /// <summary>An owner who answers every activation one way, journaling the question and a grant as the Host does.</summary>
    private sealed class Owner(KernelBench bench, bool approve) : IOwnerDecisions
    {
        public SessionId Session { get; set; }

        public bool Attended { get; init; } = true;

        public List<(string Verifier, Sha256Digest Definition, IReadOnlyList<ApprovalField> Fields)> Asked { get; } = [];

        public ControlConsumption? Granted { get; private set; }

        public async Task<ControlConsumption?> AskActivationAsync(SessionId sessionId, PolicyRevision policyRevision, string verifierId, Sha256Digest definitionDigest, IReadOnlyList<ApprovalField> fields, CancellationToken cancellationToken)
        {
            Asked.Add((verifierId, definitionDigest, fields));
            if (!approve)
            {
                return null;
            }

            var id = ApprovalId.New(bench.Journal.Ids);
            Sha256Digest digest = OwnerDecisionDigest.Activate(verifierId, definitionDigest);
            await bench.AppendToSessionAsync(Session, new ApprovalControlRequested(id, ApprovalSubjects.VerifierActivate, digest, policyRevision), new ApprovalGranted(id));
            Granted = new ControlConsumption(id, digest);
            return Granted;
        }
    }
}
