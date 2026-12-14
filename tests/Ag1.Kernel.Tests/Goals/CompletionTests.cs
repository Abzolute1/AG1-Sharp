using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Verification;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The completion transaction's outcomes (design spec P4.4 contract 10, rows 4 to 7; plan revision 46, T1, T2,
/// R2 to R5): the user's review for a goal with no verifier, for sources that drifted and for changed verifier inputs;
/// the goal's completion, with its baseline failures, when every check holds. Each is one batch of
/// <c>goal.committing</c>, the outcome and <c>op.succeeded</c>.
/// </summary>
public sealed class CompletionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Direct => new("Pass the tests", [], GoalMode.Direct);

    [Fact]
    public async Task Every_check_holding_completes_the_goal_with_its_baseline_failures_and_evidence_cited_twice_counts_once()
    {
        // Build passes and the test fails at baseline; after the fix the test fails once more, then passes, and so does the build.
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, "Built\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, "Built\n", exitCode: 0),
        ]);
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            _ => Call("write", """{"path":"src/Fix.cs","content":"class F;","expectedSha256":"absent"}"""),
            _ => Check("test"),
            _ => Check("test"),
            _ => Check("build"),
            requests => Complete([Receipts(requests)[3], Receipts(requests)[4], Receipts(requests)[3]]),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        VerificationRecorded[] receipts = [.. events.OfType<VerificationRecorded>()];
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        int committing = Index(events, payload => payload is GoalCommitting);
        GoalCompleted completed = Assert.IsType<GoalCompleted>(events[committing + 1]);
        Assert.Equal([true, true, false, false, false], receipts.Select(static receipt => receipt.Baseline));
        Assert.Equal([receipts[3].ReceiptId, receipts[4].ReceiptId], completed.Receipts);

        // Only the baseline's own failure is listed: not the baseline's pass, not the failure after the fix.
        Assert.Equal([receipts[1].ReceiptId], completed.BaselineFailures);
        Assert.Equal(receipts[4].SourceRevisionAfter, completed.SourceRevision);
        Assert.Equal(started.VerifierConfigDigest, completed.VerifierConfigDigest);
        Assert.IsType<OpSucceeded>(events[committing + 2]);
        Assert.Contains("\"outcome\":\"completed\"", Result(model, 7), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_goal_with_no_verifier_completes_from_executing_only_into_the_users_review_with_the_summary_kept()
    {
        var model = new ReactiveModel(_ => Complete([], "I fixed it."), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        Configure(bench, model);
        bench.Tools.Files["notes.txt"] = "plain";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(Assert.Single(events.OfType<GoalStarted>()).Verifiers);
        int verifying = Index(events, payload => payload is GoalVerifying);
        Assert.IsType<GoalCommitting>(events[verifying + 1]);
        GoalReviewRequired review = Assert.IsType<GoalReviewRequired>(events[verifying + 2]);
        Assert.IsType<OpSucceeded>(events[verifying + 3]);
        Assert.Equal([ReviewReason.NoVerifier], review.Reasons);
        Assert.Empty(review.Receipts);
        Assert.Equal("I fixed it.", Encoding.UTF8.GetString(await ReadBlobAsync(bench, review.Summary!.Value)));
        string result = Result(model, 1);
        Assert.Contains("\"outcome\":\"review_required\"", result, StringComparison.Ordinal);
        Assert.Contains("\"reasons\":[\"no_verifier\"]", result, StringComparison.Ordinal);
        Assert.Contains("only the user accepts it", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sources_changed_after_the_check_or_by_it_leave_the_goal_for_review()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            requests =>
            {
                bench.Tools.Files["src/App.cs"] = "edited outside the goal";
                return Complete(Receipts(requests));
            },
            _ => ModelScript.Say("Drifted."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["src/App.cs"] = "class A;";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        GoalReviewRequired review = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.SourceDrift], review.Reasons);
        Assert.Empty(review.ChangedPaths);
    }

    [Fact]
    public async Task A_check_that_changes_the_sources_is_no_evidence_of_them()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(_ => Check("build"), _ => Check("test"), requests => Complete(Receipts(requests)), _ => ModelScript.Say("Drifted."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", async call =>
        {
            bench.Tools.Files["obj/generated.cs"] = "written by the build " + bench.Tools.Calls.Count;
            return await ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.All(events.OfType<VerificationRecorded>(), static receipt => Assert.NotEqual(receipt.SourceRevisionBefore, receipt.SourceRevisionAfter));
        Assert.Equal([ReviewReason.SourceDrift], Assert.Single(events.OfType<GoalReviewRequired>()).Reasons);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_verifier_input_needs_the_users_review_unless_the_goal_allows_test_changes(bool allowTestChanges)
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                // Changed after the baseline and before the checks, so the sources the checks saw are the sources now.
                bench.Tools.Files["App.Tests/UnitTests.cs"] = "class T { /* the assertion removed */ }";
                bench.Tools.Files.Remove("App.Tests/Old.cs");
                bench.Tools.Files["App.Tests/New.cs"] = "class N;";
                return Check("build");
            },
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Changed."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["App.Tests/UnitTests.cs"] = "class T;";
        bench.Tools.Files["App.Tests/Old.cs"] = "class O;";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { AllowTestChanges = allowTestChanges }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        if (allowTestChanges)
        {
            Assert.Single(events.OfType<GoalCompleted>());
            Assert.Empty(events.OfType<GoalReviewRequired>());
            return;
        }

        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.VerifierInputsModified], review.Reasons);
        Assert.Equal(["App.Tests/New.cs", "App.Tests/Old.cs", "App.Tests/UnitTests.cs"], review.ChangedPaths);
        Assert.Contains("\"changedPaths\":[\"App.Tests/New.cs\",\"App.Tests/Old.cs\",\"App.Tests/UnitTests.cs\"]", Result(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_package_json_whose_test_script_was_edited_needs_the_users_review()
    {
        // AC-4.11: the test script is the node verifier's input; a goal that weakens it cannot complete on its own.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"typecheck":"node --check src/calc.js","test":"echo ok"}}""";
                return CheckBench.Call("check", """{"kind":"build","verifier":"node"}""");
            },
            _ => CheckBench.Call("check", """{"kind":"test","verifier":"node"}"""),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("The tests pass."));
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"typecheck":"node --check src/calc.js","test":"node --test"}}""";
        bench.Tools.Files["src/calc.js"] = "export const add = (a, b) => a - b;\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.VerifierInputsModified], review.Reasons);
        Assert.Equal(["package.json"], review.ChangedPaths);
        Assert.Empty(events.OfType<GoalCompleted>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_node_goal_that_completes_on_tests_it_wrote_under_test_needs_the_users_review_unless_it_allows_test_changes(bool allowTestChanges)
    {
        // 2026-12-11: a test the model creates in test/ (named x-tests.mjs, which no *.test.* glob matches) is the verifier's input too, so
        // a passing receipt that rests on it does not complete the goal on its own.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                bench.Tools.Files["test/x-tests.mjs"] = "import test from 'node:test'; test('passes', () => {});\n";
                return CheckBench.Call("check", """{"kind":"build","verifier":"node"}""");
            },
            _ => CheckBench.Call("check", """{"kind":"test","verifier":"node"}"""),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("The tests pass."));
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"typecheck":"node --check src/calc.js","test":"node --test test/"}}""";
        bench.Tools.Files["src/calc.js"] = "export const add = (a, b) => a + b;\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Direct with { AllowTestChanges = allowTestChanges }, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        if (allowTestChanges)
        {
            Assert.Single(events.OfType<GoalCompleted>());
            Assert.Empty(events.OfType<GoalReviewRequired>());
            return;
        }

        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Equal([ReviewReason.VerifierInputsModified], review.Reasons);
        Assert.Equal(["test/x-tests.mjs"], review.ChangedPaths);
        Assert.Empty(events.OfType<GoalCompleted>());
    }

    [Theory]
    [InlineData("test/x-tests.mjs")]
    [InlineData("tests/unit.mjs")]
    [InlineData("src/lib/test/helpers.js")]
    [InlineData("src/calc-test.js")]
    [InlineData("src/calc-tests.mjs")]
    [InlineData("src/calc_test.js")]
    [InlineData("src/test-calc.js")]
    public void The_node_verifier_protects_tests_in_test_folders_and_named_as_tests(string path)
    {
        VerifierProfile node = Assert.Single(VerifierCatalog.Profiles, static profile => string.Equals(profile.Id, "node", StringComparison.Ordinal));

        Assert.Contains(node.ProtectedGlobs, glob => PathGlob.TryParse(glob, out PathGlob? parsed, out _) && parsed!.Matches(path));
        Assert.DoesNotContain(node.ProtectedGlobs, glob => PathGlob.TryParse(glob, out PathGlob? parsed, out _) && parsed!.Matches("src/calc.js"));
    }

    private static async Task<byte[]> ReadBlobAsync(KernelBench bench, Sha256Digest digest)
    {
        await using Stream content = await bench.Writer.Blobs.OpenReadAsync(digest, Ct);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, Ct);
        return buffer.ToArray();
    }
}
