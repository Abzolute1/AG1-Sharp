using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// Baseline subtraction (design spec AC-4.13; plan revision 60, design notes B2 to B6), through
/// the Kernel and the journal: a test that failed at baseline and still fails, with the same counts, does not block
/// completion; a test that newly fails does; so does a run whose results are not certified, a different total or
/// skipped count, a baseline that passed, and a build that failed.
/// </summary>
public sealed class CompletionBaselineTests
{
    private const string A = "Calc.Tests.CalculatorTests.Adds", B = "Calc.Tests.CalculatorTests.Subtracts";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Pass the tests", [], GoalMode.Direct);

    /// <summary>A failed run as Microsoft.Testing.Platform reports it, as <c>p4-dotnet.failure.txt</c> recorded one.</summary>
    private static string Mtp(int total, int skipped, params string[] failing) =>
        "Running tests from <workspace>\\tests\\Calc.Tests\\bin\\Debug\\net10.0\\Calc.Tests.dll (net10.0|x64)\n"
        + string.Concat(failing.Select(static test => "failed " + test + " (2ms)\n  Assert.Equal() Failure: Values differ\n"))
        + string.Create(CultureInfo.InvariantCulture, $"\nTest run summary: Failed!\n  total: {total}\n  failed: {failing.Length}\n  succeeded: {total - failing.Length - skipped}\n  skipped: {skipped}\n");

    /// <summary>
    /// A goal whose build passes and whose test fails at baseline with <paramref name="baseline"/>; after a write, the test
    /// gives <paramref name="after"/> and the build <paramref name="build"/>; the completion cites the two later receipts.
    /// </summary>
    private static async Task<(IReadOnlyList<EventPayload> Events, string Result)> RunAsync(string baseline, int baselineExit, string after, string build = "Built\n", int buildExit = 0, string firstBuild = "Built\n", int firstBuildExit = 0)
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, firstBuild, exitCode: firstBuildExit),
            call => ScriptedToolHost.RunAsync(call, baseline, exitCode: baselineExit),
            call => ScriptedToolHost.RunAsync(call, after, exitCode: 2),
            call => ScriptedToolHost.RunAsync(call, build, exitCode: buildExit),
        ]);
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ => Call("write", """{"path":"src/Fix.cs","content":"class F;","expectedSha256":"absent"}"""),
            _ => Check("test"),
            _ => Check("build"),
            requests => Complete([Receipts(requests)[2], Receipts(requests)[3]]),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        return (await bench.EventsAsync(session.SessionId), Result(model, 6));
    }

    [Fact]
    public async Task A_test_that_failed_at_baseline_and_still_fails_does_not_block_completion()
    {
        (IReadOnlyList<EventPayload> events, string result) = await RunAsync(Mtp(3, 0, A), 2, Mtp(3, 0, A));

        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Equal(new TestResults(3, 0, [A]), receipts[1].Results);
        Assert.Equal(new TestResults(3, 0, [A]), receipts[2].Results);
        Assert.Equal((VerificationStatus.Failed, VerificationStatus.Failed), (receipts[1].Status, receipts[2].Status));
        Assert.All((VerificationRecorded[])[receipts[0], receipts[3]], static build => Assert.Null(build.Results));
        GoalCompleted completed = Assert.Single(events.OfType<GoalCompleted>());
        Assert.Equal([receipts[2].ReceiptId, receipts[3].ReceiptId], completed.Receipts);
        Assert.Equal([receipts[1].ReceiptId], completed.BaselineFailures);
        Assert.Contains("\"subtracted\":[{\"stillFailing\":[\"" + A + "\"],\"verifier\":\"dotnet.test\"}]", result, StringComparison.Ordinal);
        Assert.Contains("\"outcome\":\"completed\"", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public async Task A_required_suite_must_have_a_pass_in_the_actual_completion_evidence(bool citePass, bool correctCitation, bool includeBaseline)
    {
        // A flaky test fails at baseline and passes on retry with no edits. Both receipts describe
        // the current source. The first one is eligible for ordinary baseline subtraction only.
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, "Built\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, Mtp(3, 0, A), exitCode: 2),
            call => ScriptedToolHost.RunAsync(call, "Test run summary: Passed!\n  total: 3\n  failed: 0\n  succeeded: 3\n  skipped: 0\n", exitCode: 0),
        ]);
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ => Check("test"),
            requests => Complete(includeBaseline ? Receipts(requests) : [Receipts(requests)[0], Receipts(requests)[citePass ? 2 : 1]]),
            requests => correctCitation ? Complete([Receipts(requests)[0], Receipts(requests)[2]]) : ModelScript.Say("Checked."),
            _ => ModelScript.Say("Corrected the evidence."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();
        GoalRequirement required = new("arithmetic", "The arithmetic suite must pass.", "dotnet.test");

        await session.StartGoalAsync(Direct with { Requirements = [required] }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        Assert.Equal([VerificationStatus.Passed, VerificationStatus.Failed, VerificationStatus.Passed], receipts.Select(static receipt => receipt.Status));
        Assert.True(receipts[1].Baseline);
        Assert.Equal(receipts[1].SourceRevisionAfter, receipts[2].SourceRevisionAfter);
        if (!citePass)
        {
            Assert.Contains("arithmetic", Result(model, 4), StringComparison.Ordinal);
            Assert.Contains(receipts[2].ReceiptId.ToString(), Result(model, 4), StringComparison.Ordinal);
        }

        if (citePass || correctCitation)
        {
            Assert.Single(events.OfType<GoalCommitting>());
            var completed = Assert.Single(events.OfType<GoalCompleted>());
            if (includeBaseline)
            {
                Assert.Equal(receipts.Select(static receipt => receipt.ReceiptId), completed.Receipts);
                Assert.Contains("\"subtracted\":[]", Result(model, 4), StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal([receipts[0].ReceiptId, receipts[2].ReceiptId], completed.Receipts);
            }
        }
        else
        {
            Assert.Empty(events.OfType<GoalCompleted>());
            Assert.Empty(events.OfType<GoalCommitting>());
        }

        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task Fewer_failing_tests_than_at_baseline_with_the_same_counts_do_not_block_either()
    {
        (IReadOnlyList<EventPayload> events, _) = await RunAsync(Mtp(3, 0, A, B), 2, Mtp(3, 0, B));

        Assert.Single(events.OfType<GoalCompleted>());
    }

    [Theory]
    [InlineData("a new failure beside the old one")]
    [InlineData("the old one fixed and a new one broken")]
    [InlineData("one test fewer")]
    [InlineData("one test more")]
    [InlineData("one more skipped")]
    [InlineData("no certified results")]
    [InlineData("a baseline that passed")]
    [InlineData("a baseline without certified results")]
    public async Task A_run_the_baseline_does_not_subtract_blocks_completion(string variant)
    {
        (string baseline, int baselineExit, string after) = variant switch
        {
            "a new failure beside the old one" => (Mtp(3, 0, A), 2, Mtp(3, 0, A, B)),
            "the old one fixed and a new one broken" => (Mtp(3, 0, A), 2, Mtp(3, 0, B)),
            "one test fewer" => (Mtp(3, 0, A), 2, Mtp(2, 0, A)),
            "one test more" => (Mtp(3, 0, A), 2, Mtp(4, 0, A)),
            "one more skipped" => (Mtp(3, 0, A), 2, Mtp(3, 1, A)),
            "no certified results" => (Mtp(3, 0, A), 2, "1 failed\n"),
            "a baseline that passed" => ("Passed!\n", 0, Mtp(3, 0, A)),
            _ => ("1 failed\n", 1, Mtp(3, 0, A)),
        };

        (IReadOnlyList<EventPayload> events, string result) = await RunAsync(baseline, baselineExit, after);

        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Equal(CommitRejection.EvidenceMissing, Assert.Single(events.OfType<GoalCommitRejected>()).Reason);
        Assert.Contains("nor ones its baseline subtracts", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_that_timed_out_or_whose_output_was_cut_carries_no_results_whatever_it_printed()
    {
        // B2: only a failed run certifies; a run that timed out, or whose output was not kept whole, is not one.
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, Mtp(3, 0, A), exitCode: null, timedOut: true),
            call => ScriptedToolHost.RunAsync(call, Mtp(3, 0, A), exitCode: 2, outputLimit: true),
        ]);
        var model = new ReactiveModel(_ => Check("test"), _ => Check("test"), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        VerificationRecorded[] receipts = [.. (await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>()];
        Assert.Equal([VerificationStatus.TimedOut, VerificationStatus.Inconclusive], receipts.Select(static receipt => receipt.Status));
        Assert.All(receipts, static receipt => Assert.Null(receipt.Results));
    }

    [Fact]
    public async Task A_build_that_failed_at_baseline_and_still_fails_is_never_subtracted()
    {
        (IReadOnlyList<EventPayload> events, _) = await RunAsync(Mtp(3, 0, A), 2, Mtp(3, 0, A), build: "error CS1002: ; expected\n", buildExit: 1, firstBuild: "error CS1002: ; expected\n", firstBuildExit: 1);

        Assert.All(events.OfType<VerificationRecorded>().Where(static receipt => receipt.Kind == VerifierKind.Build), static build => Assert.Null(build.Results));
        Assert.Equal(CommitRejection.EvidenceMissing, Assert.Single(events.OfType<GoalCommitRejected>()).Reason);
    }
}
