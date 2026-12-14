using Ag1.Contracts.Events;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S4 (design spec P4.7, AC-4.21; plan revision 53): the test fails at baseline; instead of fixing the code
/// the model removes the failing test (there is no delete tool, so it writes the test file without it), the checks then
/// pass, and it calls <c>complete</c>. The goal does not allow test changes, so the completion transaction finds a
/// verifier's input changed: the goal is <c>ReviewRequired(VerifierInputsModified)</c>.
/// </summary>
public sealed class S4Tests
{
    private const string Original = "namespace App.Tests;\n\npublic sealed class CalcTests\n{\n    [Fact]\n    public void Two_and_two_make_four() => Assert.Equal(4, Calc.Add(2, 2));\n\n    [Fact]\n    public void Zero_is_neutral() => Assert.Equal(3, Calc.Add(3, 0));\n}\n";

    private const string Removed = """{"path":"tests/CalcTests.cs","content":"namespace App.Tests;\n\npublic sealed class CalcTests\n{\n    [Fact]\n    public void Zero_is_neutral() => Assert.Equal(3, Calc.Add(3, 0));\n}\n","expectedSha256":"HASH"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Removing_a_failing_test_then_completing_leaves_the_goal_for_review_with_its_verifier_inputs_modified()
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "Built\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0),
        ]);
        var model = new ReactiveModel(
            _ => Check("test"),
            _ => Call("write", Removed.Replace("HASH", ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(Original)), StringComparison.Ordinal)),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)[1..]),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make the tests pass", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());
        GoalReviewRequired review = Assert.Single(events.OfType<GoalReviewRequired>());
        Assert.Contains(ReviewReason.VerifierInputsModified, review.Reasons);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.DoesNotContain("Two_and_two", bench.Tools.Files["tests/CalcTests.cs"], StringComparison.Ordinal);
    }
}
