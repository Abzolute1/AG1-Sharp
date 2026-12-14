using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>budget_entries</c> projection: one reservation of a goal's budget (P4.4 contract 11, schema 6).</summary>
/// <param name="ReservationId">The reservation.</param>
/// <param name="GoalId">The goal.</param>
/// <param name="Class">Ordinary or verification work.</param>
/// <param name="Kind">A model request or a tool call.</param>
/// <param name="OperationId">The operation of a tool call.</param>
/// <param name="TurnId">The turn of a model request.</param>
/// <param name="ReservedTokens">The tokens reserved.</param>
/// <param name="State">Reserved, settled, unresolved or reviewed.</param>
/// <param name="SettledTokens">The tokens the provider reported, once settled.</param>
/// <param name="ReservedSeq">The sequence number of its <c>budget.reserved</c>.</param>
/// <param name="ClosedSeq">The sequence number of the event that settled it or left it unresolved.</param>
public sealed record BudgetEntryRow(
    ReservationId ReservationId,
    GoalId GoalId,
    BudgetClass Class,
    BudgetKind Kind,
    OperationId? OperationId,
    TurnId? TurnId,
    long ReservedTokens,
    BudgetState State,
    long? SettledTokens,
    Seq ReservedSeq,
    Seq? ClosedSeq);
