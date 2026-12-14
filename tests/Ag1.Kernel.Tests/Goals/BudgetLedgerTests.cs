using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Goals;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The ledger's arithmetic at its edges (P4.4 contract 11; plan revision 47, B3, B5, R4): the time is up at its
/// limit, ordinary work stops at the limit minus the reserve, and a reservation fits exactly what the journal accepts.
/// </summary>
public sealed class BudgetLedgerTests
{
    // 100 tokens, 1,000 ms, 10 tool calls, 20 requests: reserves of 15, 150, 2 and 3.
    private static readonly GoalBudgets Limits = new(100, 1_000, 10, 20);

    [Fact]
    public void The_time_is_up_at_its_limit_and_ordinary_work_stops_at_its_ceiling()
    {
        var ledger = new BudgetLedger(Limits);

        Assert.Equal((false, true), (ledger.OutOfTime(999), ledger.OutOfTime(1_000)));
        Assert.Equal((false, true), (ledger.OnlyVerificationRemains(849), ledger.OnlyVerificationRemains(850)));
        // A reservation itself is ordinary up to the ceiling, as the journal accepts it; F-6 holds from the ceiling on.
        Assert.Equal((BudgetClass.Normal, BudgetClass.Verification), (ledger.ClassFor(0, 1, 0, 850), ledger.ClassFor(0, 1, 0, 851)));
        Assert.Null(ledger.ClassFor(0, 1, 0, 1_001));
    }

    [Fact]
    public void Ordinary_requests_or_tokens_at_their_ceiling_leave_only_verification()
    {
        // 17 ordinary requests of 20 reach the ceiling of the requests; no tool call has been made.
        var requests = new BudgetLedger(Limits);
        for (int request = 1; request <= 17; request++)
        {
            Assert.False(requests.OnlyVerificationRemains(0));
            requests.Apply(new BudgetReserved(new ReservationId((ulong)request), new GoalId(9), BudgetClass.Normal, BudgetKind.ModelRequest, 0, TurnId: new TurnId(5), EstimatedInput: 0, MaximumOutput: 0, Margin: 0));
            requests.Apply(new BudgetSettled(new ReservationId((ulong)request), 0));
        }

        // 85 ordinary tokens of 100 reach the ceiling of the tokens.
        var tokens = new BudgetLedger(Limits);
        tokens.Apply(new BudgetReserved(new ReservationId(1), new GoalId(9), BudgetClass.Normal, BudgetKind.ModelRequest, 85, TurnId: new TurnId(5), EstimatedInput: 0, MaximumOutput: 0, Margin: 85));

        Assert.True(requests.OnlyVerificationRemains(0));
        Assert.True(tokens.OnlyVerificationRemains(0));
    }

    [Fact]
    public void A_reservation_fits_up_to_each_ceiling_and_limit_and_not_one_more()
    {
        var ledger = new BudgetLedger(Limits);
        ledger.Apply(new BudgetReserved(new ReservationId(1), new GoalId(9), BudgetClass.Normal, BudgetKind.ModelRequest, 80, TurnId: new TurnId(5), EstimatedInput: 0, MaximumOutput: 0, Margin: 80));

        Assert.True(ledger.Fits(BudgetClass.Normal, 5, 0, 1, 0));
        Assert.False(ledger.Fits(BudgetClass.Normal, 6, 0, 1, 0));
        Assert.True(ledger.Fits(BudgetClass.Verification, 20, 0, 1, 0));
        Assert.False(ledger.Fits(BudgetClass.Verification, 21, 0, 1, 0));

        // Settled at less than it reserved, the request is charged what it used.
        ledger.Apply(new BudgetSettled(new ReservationId(1), 10));
        Assert.Equal((10L, 0L, 1L), ledger.Spent(normalOnly: false));
        Assert.False(ledger.Exhausted);
    }
}
