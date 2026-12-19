using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// Coordinates paid requests that can run concurrently against a shared session or daily limit.
/// </summary>
public interface ISpendCoordinator : ISpendGate
{
    /// <summary>
    /// Checks the limit and waits if other requests are using the remaining allowance. The caller releases
    /// the claim once its usage is recorded or it fails. A ceiling of zero has no known charge.
    /// A parallel caller can supply <paramref name="waitForRoom"/> to pass its turn to a child
    /// whose answer must be recorded before the balance can change. Always recheck after it returns.
    /// </summary>
    /// <exception cref="Errors.Ag1Exception">The recorded spend has reached an applicable limit.</exception>
    ValueTask<IDisposable?> AdmitAsync(SessionId session, long ceilingPicos, Func<Task, CancellationToken, Task>? waitForRoom, CancellationToken cancellationToken);
}
