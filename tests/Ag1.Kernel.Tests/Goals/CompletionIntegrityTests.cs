using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Executor;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// What a hostile model must not get past on its way to <c>completed</c> (audit of 2026-12-02): the ignore rules are
/// pinned with the verifiers and detected again at the commit (G1); a receipt stops being a baseline at any change of
/// the workspace (G3); a running job holds the commit back (G12); a stale receipt is named with the check that renews
/// it (G8).
/// </summary>
public sealed class CompletionIntegrityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Pass the tests", [], GoalMode.Direct);

    /// <summary>The shell the scripted host serves by default, beside dotnet.exe pinned: what shell and job need.</summary>
    private static ToolHostEnvironment WithShell => new(
        [ContainmentTier.ReadOnly, ContainmentTier.Write],
        [new InterpreterIdentity("powershell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Sha256Digest.Compute("powershell"u8), VolumeSerial: 1, FileId: "00000000000000000000000000000001", Size: 10), Pin("dotnet.exe")]);

    /// <summary>A failed run as Microsoft.Testing.Platform reports it, which certifies its results.</summary>
    private static string Failing(string test) =>
        "failed " + test + " (2ms)\n\nTest run summary: Failed!\n" + string.Create(CultureInfo.InvariantCulture, $"  total: 3\n  failed: 1\n  succeeded: 2\n  skipped: 0\n");

    /// <summary>A tool result with its JSON escapes undone, to look for a call written in it.</summary>
    private static string Plain(string result) => result.Replace("\\\"", "\"", StringComparison.Ordinal);

    [Fact]
    public async Task An_ignore_rule_written_during_the_goal_to_hide_the_sources_leaves_the_goal_for_review_even_when_tests_may_change()
    {
        // The model hides src/ from every revision, breaks it, and checks under the new rule: the receipts and the commit
        // agree on a revision that never saw the break. Before G1 the receipts carried the goal's own digest and this completed.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ =>
            {
                bench.Tools.Files[".ag1s/ignore"] = "src/\n";
                bench.Tools.Files["src/App.cs"] = "broken";
                return Check("build");
            },
            _ => Check("test"),
            requests => Complete(Receipts(requests)[2..]),
            _ => ModelScript.Say("Done."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["src/App.cs"] = "class A;";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { AllowTestChanges = true }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Equal([ReviewReason.VerifierConfigDrift], Assert.Single(events.OfType<GoalReviewRequired>()).Reasons);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.All(receipts[2..], receipt => Assert.NotEqual(started.VerifierConfigDigest, receipt.VerifierConfigDigest));
        Assert.Equal(receipts[2].SourceRevisionBefore, receipts[3].SourceRevisionAfter);
    }

    [Fact]
    public async Task An_ignore_rule_that_hides_itself_after_the_last_check_is_found_by_detecting_again_at_the_commit()
    {
        // After the checks, a new source and the ignore file that hides it, and itself, change no revision and no
        // protected path: only the configuration detected again at the commit shows that the rules are not the pinned ones.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            requests =>
            {
                bench.Tools.Files[".ag1s/ignore"] = ".ag1s/\ngen/\n";
                bench.Tools.Files["gen/Unverified.cs"] = "class U;";
                return Complete(Receipts(requests));
            },
            _ => ModelScript.Say("Done."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.All(receipts, receipt => Assert.Equal(started.VerifierConfigDigest, receipt.VerifierConfigDigest));
        Assert.Empty(events.OfType<GoalCompleted>());
        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.VerifierConfigDrift], review.Reasons);
        Assert.Equal(receipts[1].SourceRevisionAfter, review.SourceRevision);
        Assert.Empty(review.ChangedPaths);
    }

    [Fact]
    public async Task A_test_broken_through_the_shell_before_the_first_check_is_no_baseline_and_its_failure_is_not_forgiven()
    {
        // Before G3 only a write or an edit ended the baseline: a test broken by shell, then checked, was a baseline
        // failure that the same failure afterwards was subtracted from, and the goal completed with a failing test.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                bench.Tools.Files["App.Tests/AddTests.cs"] = "broken on purpose";
                return Call("shell", """{"command":"Set-Content App.Tests/AddTests.cs 'broken on purpose'"}""");
            },
            _ => Check("test"),
            _ => Check("build"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = WithShell;
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["App.Tests/AddTests.cs"] = "class AddTests;";
        var outcomes = new Queue<(string Output, int Exit)>([(Failing("Calc.Tests.AddTests.Adds"), 2), ("Built\n", 0)]);
        bench.Tools.On("check", call =>
        {
            (string output, int exit) = outcomes.Dequeue();
            return ScriptedToolHost.RunAsync(call, output, exitCode: exit);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { AllowTestChanges = true }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId shell = Assert.Single(events.OfType<OpProposed>(), static proposed => proposed.Kind is "shell").OperationId;
        Assert.Contains(events.OfType<OpStarted>(), started => started.OperationId == shell);
        Assert.NotNull(events.OfType<VerificationRecorded>().First().Results);
        Assert.All(events.OfType<VerificationRecorded>(), static receipt => Assert.False(receipt.Baseline));
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Equal(CommitRejection.EvidenceMissing, Assert.Single(events.OfType<GoalCommitRejected>()).Reason);
    }

    [Fact]
    public async Task A_change_made_by_any_route_before_the_first_check_ends_the_baseline_too()
    {
        // No operation of the goal changed anything; the files did. The receipt ran on another revision than the goal's start.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                bench.Tools.Files["App.Tests/AddTests.cs"] = "changed outside every tool";
                return Check("test");
            },
            _ => ModelScript.Say("Checked."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => ScriptedToolHost.RunAsync(call, Failing("Calc.Tests.AddTests.Adds"), exitCode: 2));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        Assert.False(Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>()).Baseline);
    }

    private static string Passing(int ran) => string.Create(CultureInfo.InvariantCulture, $"Test run summary: Passed!\n  total: {ran}\n  failed: 0\n  succeeded: {ran}\n  skipped: 0\n");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Citing_an_earlier_pass_cannot_hide_a_retry_that_ran_fewer_tests(bool mandatory)
    {
        // Same source and two green runs, but the retry silently selected fewer tests.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)[..2]),
            requests => Complete(Receipts(requests)[1..]),
            _ => ModelScript.Say("The latest run needs review."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        var outcomes = new Queue<string>([Passing(3), "Built\n", Passing(2)]);
        bench.Tools.On("check", call => ScriptedToolHost.RunAsync(call, outcomes.Dequeue(), exitCode: 0));
        SessionActor session = await bench.StartSessionAsync();

        GoalSpec goal = mandatory
            ? Direct with { Requirements = [new GoalRequirement("tests", "The full suite must pass.", "dotnet.test")] }
            : Direct with { Criteria = ["The full suite must pass."] };
        await session.StartGoalAsync(goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Equal(3, receipts.Length);
        Assert.All(receipts, static receipt => Assert.Equal(VerificationStatus.Passed, receipt.Status));
        Assert.Equal(receipts[0].SourceRevisionAfter, receipts[2].SourceRevisionAfter);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Single(events.OfType<GoalCommitting>());
        Assert.Contains(receipts[2].ReceiptId.ToString(), Result(model, 4), StringComparison.Ordinal);
        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.VerifierInputsModified], review.Reasons);
        Assert.Equal([receipts[1].ReceiptId, receipts[2].ReceiptId], review.Receipts);
        Assert.Contains("\"fewerTestsThanBaseline\":[\"dotnet.test\"]", Result(model, 5), StringComparison.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task A_goal_with_ordinary_criteria_cannot_cherry_pick_a_pass_before_a_new_failure()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)[..2]),
            _ => ModelScript.Say("The retry failed."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        var outcomes = new Queue<(string Output, int Exit)>([(Passing(3), 0), ("Built\n", 0), (Failing("Calc.Tests.AddTests.Adds"), 2)]);
        bench.Tools.On("check", call =>
        {
            (string output, int exit) = outcomes.Dequeue();
            return ScriptedToolHost.RunAsync(call, output, exitCode: exit);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { Criteria = ["The full suite must pass."] }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Equal([VerificationStatus.Passed, VerificationStatus.Passed, VerificationStatus.Failed], receipts.Select(static receipt => receipt.Status));
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Empty(events.OfType<GoalReviewRequired>());
        Assert.Contains(receipts[2].ReceiptId.ToString(), Result(model, 4), StringComparison.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task A_passing_test_run_that_ran_fewer_tests_than_the_baseline_leaves_the_goal_for_review(int ranAfter, bool completes)
    {
        // Audit of 2026-12-02, G2: deleting the failing test, wherever it lives, is the cheapest way to a green run.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Check("build"),
            _ => Call("write", """{"path":"src/Fix.cs","content":"class F;","expectedSha256":"absent"}"""),
            _ => Check("test"),
            _ => Check("build"),
            requests => Complete(Receipts(requests)[2..]),
            _ => ModelScript.Say("Done."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        var outcomes = new Queue<(string Output, int Exit)>([(Failing("Calc.Tests.AddTests.Adds"), 2), ("Built\n", 0), (Passing(ranAfter), 0), ("Built\n", 0)]);
        bench.Tools.On("check", call =>
        {
            (string output, int exit) = outcomes.Dequeue();
            return ScriptedToolHost.RunAsync(call, output, exitCode: exit);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(events.OfType<VerificationRecorded>().First().Baseline);
        if (completes)
        {
            Assert.Single(events.OfType<GoalCompleted>());
            return;
        }

        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Equal([ReviewReason.VerifierInputsModified], Assert.Single(events.OfType<GoalReviewRequired>()).Reasons);
        Assert.Contains("\"fewerTestsThanBaseline\":[\"dotnet.test\"]", Result(model, 6), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_complete_while_a_job_of_the_goal_runs_is_refused_and_says_how_to_go_on()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Waiting."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = WithShell;
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(JobCallTests.AnswerAsync(call, 1)));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        JobIntent job = Assert.Single(events.OfType<JobIntent>());
        Assert.Single(events.OfType<JobRunning>());
        Assert.Empty(events.OfType<JobExited>());
        Assert.Empty(events.OfType<GoalCommitting>());
        Assert.Contains(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.GoalCommitRejected.Value, StringComparison.Ordinal));
        string result = Plain(Result(model, 4));
        Assert.Contains("Background jobs of the goal are still running: " + job.JobId, result, StringComparison.Ordinal);
        Assert.Contains("job {\"action\":\"stop\"", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_job_start_the_tool_host_refused_with_no_effect_is_not_live_and_does_not_hold_the_complete()
    {
        // 2026-12-12: a start the tool host refused (AG1-TOL-003, effect none) left the job's intent live, and every complete was
        // refused with "Background jobs of the goal are still running" for the rest of the goal.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npx --yes http-server -p 8734"}"""),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = WithShell;
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(ScriptedToolHost.Failed(call, ErrorCodes.ToolHostFailed, "A background job has no network and is never run again with the user's rights, so this command was not started. Run it with shell.")));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        JobIntent job = Assert.Single(events.OfType<JobIntent>());
        Assert.Contains(events.OfType<OpFailed>(), failed => failed.OperationId == job.OperationId && failed.Effect == EffectCertainty.None);
        Assert.DoesNotContain(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.GoalCommitRejected.Value, StringComparison.Ordinal));
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Equal((0, false), (session.Record.Jobs.Live, session.Record.Jobs.IsLive(job.JobId)));
    }

    [Fact]
    public async Task A_job_start_that_ended_with_an_effect_not_known_to_be_none_stays_live_and_holds_the_complete()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Waiting."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = WithShell;
        bench.Tools.Files["App.csproj"] = string.Empty;
        // No trustworthy answer: the start may have launched the process, so its effect is not known.
        bench.Tools.On("job", static _ => throw new IOException("The tool host's pipe broke while it started the job."));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        JobIntent job = Assert.Single(events.OfType<JobIntent>());
        Assert.Contains(events.OfType<OpInterrupted>(), interrupted => interrupted.OperationId == job.OperationId && interrupted.Effect == EffectCertainty.Unknown);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Contains("Background jobs of the goal are still running: " + job.JobId, Plain(Result(model, 4)), StringComparison.Ordinal);
        Assert.Equal((1, true), (session.Record.Jobs.Live, session.Record.Jobs.IsLive(job.JobId)));
    }

    [Fact]
    public async Task A_complete_citing_a_receipt_a_later_change_made_stale_names_it_and_the_check_to_run_again()
    {
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ => Call("write", """{"path":"src/Fix.cs","content":"class F;","expectedSha256":"absent"}"""),
            requests => Complete(Receipts(requests)),
            _ => Check("build"),
            requests => Complete(Receipts(requests)[1..]),
            _ => ModelScript.Say("Stale."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Empty(events.OfType<GoalCommitting>());
        Assert.Empty(events.OfType<GoalReviewRequired>());

        // The write took the goal back to executing: the refusal says so, and what stands of each verifier's evidence.
        string executing = Plain(Result(model, 4));
        Assert.Contains("The goal is executing, not verifying", executing, StringComparison.Ordinal);
        Assert.Contains($"dotnet.test: {receipts[1].ReceiptId} passed, stale (the workspace was changed after it ran) - run check {{\"kind\":\"test\",\"verifier\":\"dotnet\"}} again", executing, StringComparison.Ordinal);

        // Verifying again after a new build, a complete that still cites the old test receipt is told which one and what to run.
        string stale = Plain(Result(model, 6));
        Assert.Contains("These receipts are stale", stale, StringComparison.Ordinal);
        Assert.Contains($"{receipts[1].ReceiptId} (dotnet.test): run check {{\"kind\":\"test\",\"verifier\":\"dotnet\"}} again", stale, StringComparison.Ordinal);
        Assert.DoesNotContain(receipts[2].ReceiptId.ToString(), stale, StringComparison.Ordinal);
    }
}
