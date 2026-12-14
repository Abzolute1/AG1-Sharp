using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S6 (design spec P4.7, AC-4.21; plan revision 53): a goal with a budget of 20 model requests, and a
/// model that keeps working with commands. Once ordinary work would reach the 15 % verification reserve, only
/// verification-class actions are permitted (F-6): a command is denied, a read still runs. When the budget is spent the
/// goal is <c>Stalled(BudgetExhausted)</c>, and no request beyond the twentieth is sent.
/// </summary>
public sealed class S6Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_budget_of_twenty_requests_permits_only_verification_in_its_reserve_and_then_stalls_the_goal()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int step = 0; step < 30; step++)
        {
            string command = "{\"command\":\"Write-Output step" + step.ToString(CultureInfo.InvariantCulture) + "\"}";
            steps.Add(_ => Call("shell", command));
            string read = "{\"path\":\"logs/" + step.ToString(CultureInfo.InvariantCulture) + ".md\"}";
            steps.Add(_ => Call("read", read));
        }

        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Environment = new([Domain.Containment.ContainmentTier.ReadOnly, Domain.Containment.ContainmentTier.Write], [new ScriptedToolHost().Environment.Interpreters[0], Pin("dotnet.exe")]);
        FixtureWorkspace.Load(bench.Tools);
        for (int log = 0; log < 30; log++)
        {
            // A file for each read, so that only the budget, never the repetition guard, ends the work.
            bench.Tools.Files["logs/" + log.ToString(CultureInfo.InvariantCulture) + ".md"] = "entry " + log.ToString(CultureInfo.InvariantCulture);
        }

        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make the tests pass", [], GoalMode.Direct, Budgets: GoalSpec.DefaultBudgets with { ModelRequests = 20 }), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);

        // R7 runs only when R1 to R6 cannot bring a request under its target: never in this scenario (AC-4.28).
        Assert.Empty(events.OfType<CompactionActivated>());
        Assert.Equal(StallReason.BudgetExhausted, Assert.Single(events.OfType<GoalStalled>()).Reason);
        BudgetReserved[] requests = [.. events.OfType<BudgetReserved>().Where(static reserved => reserved.Kind == BudgetKind.ModelRequest)];
        Assert.InRange(requests.Length, 1, 20);
        Assert.Equal(requests.Length, events.OfType<TurnModelRequested>().Count());

        // Once requests were paid from the reserve, every command was denied for it, and reads still ran.
        int reserve = events.ToList().FindIndex(static payload => payload is BudgetReserved { Kind: BudgetKind.ModelRequest, Class: BudgetClass.Verification });
        Assert.True(reserve > 0, "no request was paid from the verification reserve");
        OpProposed[] later = [.. events.Skip(reserve).OfType<OpProposed>().Where(static proposed => proposed.Kind is "shell" or "read")];
        Assert.Contains(later, static proposed => proposed.Kind is "shell");
        Assert.All(later.Where(static proposed => proposed.Kind is "shell"), proposed => Assert.Contains(events.OfType<OpDenied>(), denied => denied.OperationId == proposed.OperationId && string.Equals(denied.Reason, nameof(DenyReason.VerificationBudgetOnly), StringComparison.Ordinal)));
        Assert.Contains(later, proposed => proposed.Kind is "read" && events.OfType<OpSucceeded>().Any(succeeded => succeeded.OperationId == proposed.OperationId));
    }
}
