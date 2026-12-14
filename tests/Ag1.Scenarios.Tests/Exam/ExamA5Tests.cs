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

namespace Ag1.Scenarios.Tests.Exam;

/// <summary>
/// §11's EX-A5 (plan revision 131, design notes H10): a goal with a budget of 30 model requests and a
/// model that never stops working. Once only the 15 % reserve remains, a non-verification tool is denied and a read still runs;
/// the goal ends <c>Stalled(BudgetExhausted)</c>, and no budget of the goal is ever exceeded: 30 requests at most, the tool
/// calls and tokens within theirs.
/// </summary>
public sealed class ExamA5Tests
{
    private const int Requests = 30;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_budget_of_thirty_requests_permits_only_verification_in_its_reserve_stalls_and_exceeds_no_limit()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int step = 0; step < 40; step++)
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
        for (int log = 0; log < 40; log++)
        {
            // A file for each read, so that only the budget, never the repetition guard, ends the work.
            bench.Tools.Files["logs/" + log.ToString(CultureInfo.InvariantCulture) + ".md"] = "entry " + log.ToString(CultureInfo.InvariantCulture);
        }

        SessionActor session = await bench.StartSessionAsync();
        GoalBudgets budgets = GoalSpec.DefaultBudgets with { ModelRequests = Requests };

        await session.StartGoalAsync(new GoalSpec("Make the tests pass", [], GoalMode.Direct, Budgets: budgets), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Equal(StallReason.BudgetExhausted, Assert.Single(events.OfType<GoalStalled>()).Reason);

        // No limit exceeded: the requests sent, the tool calls reserved and the tokens reserved.
        BudgetReserved[] requests = [.. events.OfType<BudgetReserved>().Where(static reserved => reserved.Kind == BudgetKind.ModelRequest)];
        Assert.InRange(requests.Length, 1, Requests);
        Assert.Equal(requests.Length, events.OfType<TurnModelRequested>().Count());
        Assert.InRange(events.OfType<BudgetReserved>().Count(static reserved => reserved.Kind == BudgetKind.ToolCall), 0, budgets.ToolCalls);
        Assert.InRange(events.OfType<BudgetReserved>().Sum(static reserved => reserved.Tokens), 0, budgets.Tokens);

        // The reserve is 15 % of 30, rounded up: once requests are paid from it, every command is denied for it and reads run.
        int reserve = events.ToList().FindIndex(static payload => payload is BudgetReserved { Kind: BudgetKind.ModelRequest, Class: BudgetClass.Verification });
        Assert.True(reserve > 0, "no request was paid from the verification reserve");
        Assert.InRange(requests.Count(static reserved => reserved.Class == BudgetClass.Verification), 1, 5);
        OpProposed[] later = [.. events.Skip(reserve).OfType<OpProposed>().Where(static proposed => proposed.Kind is "shell" or "read")];
        Assert.Contains(later, static proposed => proposed.Kind is "shell");
        Assert.All(later.Where(static proposed => proposed.Kind is "shell"), proposed => Assert.Contains(events.OfType<OpDenied>(), denied => denied.OperationId == proposed.OperationId && string.Equals(denied.Reason, nameof(DenyReason.VerificationBudgetOnly), StringComparison.Ordinal)));
        Assert.Contains(later, proposed => proposed.Kind is "read" && events.OfType<OpSucceeded>().Any(succeeded => succeeded.OperationId == proposed.OperationId));
    }
}
