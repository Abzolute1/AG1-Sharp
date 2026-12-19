using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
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
/// A goal's start (design spec P4.4 contract 1; plan revision 43, design notes G2, G3,
/// R2 to R3): a turn whose prompt is the goal statement, in which the verifiers, the revision and the baseline manifest
/// are pinned by <c>goal.started</c> before the model is asked; a planned goal runs everything in the read-only tier
/// (AC-4.02); one goal at a time; cancelled by the user.
/// </summary>
public sealed class GoalStartTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Make the tests pass", ["dotnet test passes", "no warning"], Contracts.Events.GoalMode.Direct);

    [Fact]
    public async Task A_goal_starts_as_a_turn_of_its_statement_and_pins_the_verifiers_the_revision_and_the_baseline_before_the_model_is_asked()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("On it."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = "<Project />";
        bench.Tools.Files["App.Tests/UnitTests.cs"] = "class T;";
        bench.Tools.Files["src/App.cs"] = "class A;";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Direct, Ct);

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.True(Index(events, static payload => payload is GoalStarted) < Index(events, static payload => payload is TurnModelRequested));
        Assert.Equal(("Make the tests pass", Contracts.Events.GoalMode.Direct, false, GoalSpec.DefaultBudgets), (started.Objective, started.Mode, started.AllowTestChanges, started.Budgets));
        Assert.Equal(["dotnet test passes", "no warning"], started.Criteria, StringComparer.Ordinal);

        // The pinned verifiers are the resolved definitions, by <profile>.<kind> (R2b), with the config digest of the set.
        VerifierSet set = VerifierSet.Resolve(Detected("App.csproj"), bench.Tools.Environment);
        Assert.Equal(
            set.Definitions.Select(static definition => new PinnedVerifier(definition.PinnedId, "dotnet", string.Equals(definition.Kind, "build", StringComparison.Ordinal) ? VerifierKind.Build : VerifierKind.Test, definition.Digest)),
            started.Verifiers);
        Assert.Equal(["dotnet.build", "dotnet.test"], started.Verifiers.Select(static verifier => verifier.VerifierId), StringComparer.Ordinal);
        Assert.Equal(set.ConfigDigest(), started.VerifierConfigDigest);
        Assert.Equal((await bench.Tools.GetWorkspaceRevisionAsync(session.SessionId, default, WorkspaceRevisionMode.Content, Ct)).Revision, started.SourceRevision);

        // The baseline manifest holds the files the protected globs match, with their digests.
        string manifest = Encoding.UTF8.GetString(await ReadBlobAsync(bench, started.BaselineManifest));
        string hex = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("class T;"));
        // It records the globs it was taken over, sorted, so that completion compares like with like (plan revision 46, R4).
        Assert.Equal("{\"files\":[{\"path\":\"App.Tests/UnitTests.cs\",\"sha256\":\"" + hex + "\"}],\"globs\":[\"**/*.runsettings\",\"**/*.sln\",\"**/*.slnf\",\"**/*.slnx\",\"**/*Test*/**\",\"**/*Tests.csproj\","
            + "\"**/Directory.Build.props\",\"**/Directory.Build.rsp\",\"**/Directory.Build.targets\",\"**/testconfig.json\",\"**/xunit.runner.json\",\".ag1s/**\",\"global.json\"]}", manifest);

        // The model was asked the goal statement, and the detection ran as one contained read-only operation.
        Assert.Contains(
            model.Requests[0].Messages.OfType<Contracts.Model.UserMessage>(),
            static message => message.Text.Contains("Goal: Make the tests pass\nAcceptance criteria:\n1. dotnet test passes\n2. no warning\nMode: direct.", StringComparison.Ordinal));
        Assert.Equal("verify.detect", Assert.Single(events.OfType<OpProposed>()).Kind);

        // The tail shows the goal to the model at every request while it has not ended (G6), and its spend right after it, in a section
        // of its own that changes when the spend does (the prompt-cache finding of 2026-12-11).
        string tail = model.Requests[0].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;
        Assert.Contains("</goal>\n<budget>\nbudget: tokens 0/2000000, model requests 0/300, tool calls 0/500, time 0s/14400s\n</budget>", tail, StringComparison.Ordinal);
        Assert.Contains(
            $"<goal>\n{started.GoalId} [executing] mode: direct\nobjective: Make the tests pass\ncriterion 1: dotnet test passes\ncriterion 2: no warning\nverifiers: dotnet.build, dotnet.test\n"

            // For each pinned verifier, its evidence, and how the goal is finished (audit of 2026-12-02, G8).
            + "evidence dotnet.build: no receipt yet - run check {\"kind\":\"build\",\"verifier\":\"dotnet\"}\n"
            + "evidence dotnet.test: no receipt yet - run check {\"kind\":\"test\",\"verifier\":\"dotnet\"}\n"
            + "to finish: check each verifier after your last change (a later change makes its receipt stale), fix any new failures, then complete citing the latest receipt of each check\n</goal>",
            tail,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_non_negotiable_requirement_is_persisted_and_shown_as_a_proof_obligation()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("On it."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = "<Project />";
        SessionActor session = await bench.StartSessionAsync();
        GoalRequirement requirement = new("puzzles", "Use the checked puzzle corpus, not invented positions.", "dotnet.test");

        await session.StartGoalAsync(Direct with { Requirements = [requirement] }, Ct);

        GoalStarted started = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        Assert.Equal([requirement], started.Requirements);
        string prompt = Assert.Single(model.Requests).Messages.OfType<Contracts.Model.UserMessage>().Single().Text;
        Assert.Contains("Non-negotiable requirements (cite each named verifier's latest result, which must pass after the last change)", prompt, StringComparison.Ordinal);
        Assert.Contains("[puzzles] Use the checked puzzle corpus, not invented positions. (proof: dotnet.test)", prompt, StringComparison.Ordinal);
        string tail = model.Requests[0].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;
        Assert.Contains("requirement puzzles: Use the checked puzzle corpus, not invented positions. - cite the latest dotnet.test receipt (it must pass, even if a failure was present at baseline)", tail, StringComparison.Ordinal);
        Assert.Contains("Cite the latest receipt of each check. Every mandatory check must pass on its latest run.", tail, StringComparison.Ordinal);
        Assert.Contains("Cite the latest dotnet.test receipt. It must pass after your last change.", GoalDriver.Prompt(new GoalRecord(started), elapsedMs: 0), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_requirement_without_a_pinned_proof_verifier_prevents_the_goal_from_starting()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Direct with { Requirements = [new GoalRequirement("source", "Download the required source.", "approved.source")] }, Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.VerifierFileInvalid), (result.Outcome, result.Error));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        Assert.Empty(model.Requests);
    }

    /// <summary>
    /// A requirement id the journal would refuse (review of 2026-12-10: <c>--requirement R1=...</c> failed as a journal payload error) is
    /// refused before anything is recorded, in words that say what an id may be.
    /// </summary>
    [Theory]
    [InlineData("R1")]
    [InlineData("needs source")]
    public async Task A_requirement_id_the_journal_would_refuse_is_refused_first_saying_what_an_id_may_be(string id)
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        MalformedValueException refused = await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(Direct with { Requirements = [new GoalRequirement(id, "Use the checked corpus.", "dotnet.test")] }, Ct));

        Assert.Contains($"'{id}'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("lower-case letters, digits", refused.Message, StringComparison.Ordinal);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>());
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task While_a_goal_is_planned_every_operation_runs_read_only_a_change_is_denied_and_no_file_changes()
    {
        var model = new ReactiveModel(
            _ => Call("write", """{"path":"notes.txt","content":"changed","expectedSha256":"absent"}"""),
            _ => Call("shell", """{"command":"Set-Content notes.txt changed"}"""),
            _ => Call("read", """{"path":"src/App.cs"}"""),
            _ => ModelScript.Say("Planned."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, .. new ScriptedToolHost().Environment.Interpreters] };
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["src/App.cs"] = "class A;";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { Mode = Contracts.Events.GoalMode.PlanFirst }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(Contracts.Events.GoalMode.PlanFirst, Assert.Single(events.OfType<GoalStarted>()).Mode);
        // Every operation proposed under the planned goal names T1; the detection before it names none, as before goals.
        Assert.All(events.Skip(Index(events, static payload => payload is GoalStarted)).OfType<OpProposed>(), static proposed => Assert.Equal(ContainmentTier.ReadOnly, proposed.Tier));
        Assert.Null(events.OfType<OpProposed>().First().Tier);
        Assert.False(bench.Tools.Files.ContainsKey("notes.txt"));
        Assert.All(bench.Tools.ToolCalls, static call => Assert.Equal(ContainmentTier.ReadOnly, call.Tier));
        // Since 2026-12-10 write is not shown while the goal is planned: the call is refused before anything reaches the tool host, with
        // what to do instead; the shell runs read-only.
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "write.refused");
        Assert.Equal(["shell", "read"], bench.Tools.ToolCalls.Select(static call => call.Tool), StringComparer.Ordinal);
        Assert.Contains("write is offered once the user accepts the plan; nothing changes the workspace while the goal is planned. Draft the plan with submit_plan, then send op submit.", Result(model, 1), StringComparison.Ordinal);
        string tail = model.Requests[0].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;
        Assert.Contains("[planning] mode: plan first\n", tail, StringComparison.Ordinal);
        Assert.Contains("planning: read and investigate only, then submit_plan; nothing can change the workspace until the user accepts a plan\n</goal>", tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task While_a_goal_is_planned_an_edit_a_job_and_an_implement_subagent_change_no_file()
    {
        // AC-4.02: the rest of the plan's list. Everything that reaches the tool host runs in T1, and nothing changes.
        string original = "class A;";
        string sha = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(original));
        var model = new ReactiveModel(
            _ => Call("edit", "{\"path\":\"src/App.cs\",\"expectedSha256\":\"" + sha + "\",\"edits\":[{\"oldText\":\"class A;\",\"newText\":\"class B;\"}]}"),
            _ => Call("job", """{"action":"start","command":"Set-Content src/App.cs changed"}"""),
            _ => Call("task", """{"profile":"implement","prompt":"Rename class A to B in src/App.cs."}"""),
            _ => Call("write", "{\"path\":\"src/App.cs\",\"content\":\"class B;\",\"expectedSha256\":\"" + sha + "\"}"),
            _ => ModelScript.Say("The workspace is read-only while planning."),
            _ => ModelScript.Say("Planned."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, .. new ScriptedToolHost().Environment.Interpreters] };
        bench.Tools.On("job", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, """{"action":"start","jobId":"job_00000000000000000000000000000001","state":"running","pid":1,"outputBytes":0,"tail":""}""")));
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["src/App.cs"] = original;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { Mode = Contracts.Events.GoalMode.PlanFirst }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(original, bench.Tools.Files["src/App.cs"]);
        Assert.All(bench.Tools.ToolCalls, static call => Assert.Equal(ContainmentTier.ReadOnly, call.Tier));
        Assert.All(events.Skip(Index(events, static payload => payload is GoalStarted)).OfType<OpProposed>(), static proposed => Assert.Equal(ContainmentTier.ReadOnly, proposed.Tier));
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "edit.refused");
        // A job is not run at all while the goal is planned: it is refused before anything starts.
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "job.refused");
        Assert.Contains("No background job runs while the goal is being planned", Result(model, 2), StringComparison.Ordinal);
        // Edit and write are not shown while the goal is planned (2026-12-10): neither reaches the policy or the tool host.
        Assert.DoesNotContain(events.OfType<OpProposed>(), static proposed => proposed.Kind is "edit" or "write");
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "write.refused");
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "task");
    }

    /// <summary>
    /// The changed-file path (2026-12-11: an edit of a file changed since it was read is made where each old text occurs once) opens no
    /// way past planning: a goal being planned edits a changed file no more than an unchanged one, and nothing reaches the tool host.
    /// </summary>
    [Fact]
    public async Task While_a_goal_is_planned_an_edit_of_a_file_changed_since_it_was_read_changes_nothing()
    {
        const string Changed = "class A;\n// added by the formatter\n";
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"src/App.cs"}"""),
            _ =>
            {
                held!.Tools.Files["src/App.cs"] = Changed;
                return Call("edit", """{"path":"src/App.cs","edits":[{"oldText":"class A;","newText":"class B;"}]}""");
            },
            _ => ModelScript.Say("The workspace is read-only while planning."),
            _ => ModelScript.Say("Planned."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        held = bench;
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Edits();
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["src/App.cs"] = "class A;\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { Mode = Contracts.Events.GoalMode.PlanFirst }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(Changed, bench.Tools.Files["src/App.cs"]);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "edit");
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "edit.refused");
        Assert.DoesNotContain(events.OfType<OpProposed>(), static proposed => proposed.Kind is "edit");
    }

    [Fact]
    public async Task A_session_pursues_one_goal_at_a_time_and_a_cancelled_goal_makes_room_for_the_next()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("One."), _ => ModelScript.Say("Two."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        Ag1Exception none = await Assert.ThrowsAnyAsync<Ag1Exception>(() => session.CancelGoalAsync(null, Ct));
        Assert.Equal(ErrorCodes.GoalPhaseInvalid, none.Code);
        await session.StartGoalAsync(Direct, Ct);
        Ag1Exception second = await Assert.ThrowsAnyAsync<Ag1Exception>(() => session.StartGoalAsync(Direct, Ct));
        Assert.Equal(ErrorCodes.GoalInProgress, second.Code);
        int turns = (await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>().Count();
        await session.CancelGoalAsync(null, Ct);
        await session.StartGoalAsync(Direct with { Objective = "Again" }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(1, turns);
        Assert.Equal("cancelled by the user", Assert.Single(events.OfType<GoalAbandoned>()).Reason);
        Assert.Equal(["Make the tests pass", "Again"], events.OfType<GoalStarted>().Select(static started => started.Objective), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_goal_that_cannot_start_ends_its_turn_failed_with_why_and_the_model_is_not_asked()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Never."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files[".ag1s/verify.json"] = "{";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult invalid = await session.StartGoalAsync(Direct, Ct);
        bench.Tools.Files.Remove(".ag1s/verify.json");
        bench.Tools.RevisionFault = _ => new ToolException(ErrorCodes.SourceTooLargeToCertify, "The workspace has more than 200,000 files.");
        TurnResult tooLarge = await session.StartGoalAsync(Direct, Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.VerifierFileInvalid), (invalid.Outcome, invalid.Error));
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.SourceTooLargeToCertify), (tooLarge.Outcome, tooLarge.Error));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task A_goal_with_no_verifier_starts_pinning_none_and_a_spec_outside_its_limits_starts_no_turn()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Fine."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(Direct with { Objective = new string('x', GoalSpec.MaxText + 1) }, Ct));
        await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(Direct with { Objective = " \n " }, Ct));
        await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(Direct with { Criteria = [.. Enumerable.Repeat("c", 21)] }, Ct));
        await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(Direct with { Budgets = Large with { ToolCalls = 0 } }, Ct));
        await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(Direct with { Mode = Contracts.Events.GoalMode.None }, Ct));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>());
        await session.StartGoalAsync(Direct with { Budgets = Large, Objective = "Two\nlines\u2028here" }, Ct);

        GoalStarted started = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        Assert.Empty(started.Verifiers);
        Assert.Equal(Large, started.Budgets);
        // The harness's own configuration is protected whatever is pinned (audit of 2026-12-02, G1).
        Assert.Equal("{\"files\":[],\"globs\":[\".ag1s/**\"]}", Encoding.UTF8.GetString(await ReadBlobAsync(bench, started.BaselineManifest)));
        string tail = model.Requests[0].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;
        Assert.Contains("verifiers: none - completing this goal will need the user's review\n", tail, StringComparison.Ordinal);
        Assert.Contains("objective: Two lines here\n", tail, StringComparison.Ordinal);
    }

    /// <summary>Limits past what was once the most a goal could have (row D-P8-115): there is no highest limit any more.</summary>
    private static readonly Contracts.Events.GoalBudgets Large = new(50_000_000, 400 * 3_600_000L, 20_000, 10_000);

    private static async Task<byte[]> ReadBlobAsync(KernelBench bench, Sha256Digest digest)
    {
        await using Stream content = await bench.Writer.Blobs.OpenReadAsync(digest, Ct);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, Ct);
        return buffer.ToArray();
    }
}
