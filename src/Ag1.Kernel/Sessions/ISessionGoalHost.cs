using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Sessions;

/// <summary>The actor owns the mailbox and turn lifetime. Goal commands enter through the same mailbox as ordinary prompts.</summary>
internal interface ISessionGoalHost
{
    SessionId SessionId { get; }

    KernelOptions Options { get; }

    KernelPorts Ports { get; }

    SessionJournal Journal { get; }

    void CancelTurn();

    Task<T> PostAsync<T>(Func<Task<T>> work);

    Task ReconfigureAsync(CancellationToken cancellationToken);

    Task<TurnResult> RunTurnAsync(string prompt, Func<ExecutionScope, OperationExecutor, CancellationToken, Task>? beforeModel, CancellationToken cancellationToken, bool continuesGoal = false, Contracts.Events.GoalMode? starting = null, OfferPick? pick = null, bool chained = false, Action<TurnId>? started = null, Contracts.Model.ImageTool? images = null);
}
