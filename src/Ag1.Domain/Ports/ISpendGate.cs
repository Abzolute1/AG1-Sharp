using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// The owner's spend limits (cost meter of 2026-12-03), asked before every model request of a session or of one of its subagents.
/// </summary>
public interface ISpendGate
{
    /// <summary>
    /// Why a request of <paramref name="session"/> may not start now, in words for the owner: which limit, how much is spent, and how
    /// to raise it; null when it may.
    /// </summary>
    ValueTask<string?> RefusalAsync(SessionId session, CancellationToken cancellationToken);
}
