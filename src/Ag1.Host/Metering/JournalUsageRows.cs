using Ag1.Domain.Ids;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Metering;

/// <summary>The cost meter's reads of the Host's journal (2026-12-03).</summary>
internal sealed class JournalUsageRows(JournalReader reader) : IUsageRows
{
    /// <inheritdoc />
    public ValueTask<IReadOnlyList<UsageDayRow>> ListAsync(SessionId? root, string fromDay, string untilDay, CancellationToken cancellationToken) =>
        reader.ListUsageAsync(root, fromDay, untilDay, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<(bool Exists, SessionId? Parent)> FindAsync(SessionId session, CancellationToken cancellationToken) =>
        await reader.FindSessionAsync(session, cancellationToken).ConfigureAwait(false) is { } row ? (true, row.ParentSessionId) : (false, null);
}
