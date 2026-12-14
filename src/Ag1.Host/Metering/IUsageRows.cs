using Ag1.Domain.Ids;
using Ag1.Journal.Rows;

namespace Ag1.Host.Metering;

/// <summary>What the cost meter reads of the journal (2026-12-03): its sums, and the line of a session's parents.</summary>
internal interface IUsageRows
{
    /// <summary>The sums of the days from <paramref name="fromDay"/> to <paramref name="untilDay"/>, of every session or of <paramref name="root"/> and its subagents.</summary>
    ValueTask<IReadOnlyList<UsageDayRow>> ListAsync(SessionId? root, string fromDay, string untilDay, CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="session"/> exists, and its parent when it is a subagent's.</summary>
    ValueTask<(bool Exists, SessionId? Parent)> FindAsync(SessionId session, CancellationToken cancellationToken);
}
