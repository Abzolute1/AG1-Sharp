namespace Ag1.LiveSmoke;

/// <summary>What a run spent and how it ended, as its transcript's last line records it.</summary>
/// <param name="Requests">Requests sent.</param>
/// <param name="Refused">Requests the gate refused to send.</param>
/// <param name="Spent">Weighted tokens charged.</param>
/// <param name="Budget">The budget.</param>
/// <param name="CostUsd">The cost at list price of the usage the provider reported.</param>
/// <param name="BudgetStop">Why the budget or the request limit stopped the run, when it did.</param>
/// <param name="ExitCode">The gate's exit code.</param>
internal sealed record RunTotals(int Requests, int Refused, long Spent, long Budget, decimal CostUsd, string? BudgetStop, int ExitCode);
