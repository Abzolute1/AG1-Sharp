using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>Read-only access to committed events. Any number of readers may exist alongside the single writer.</summary>
public interface IJournalReader : IAsyncDisposable
{
    /// <summary>Returns the journal's head.</summary>
    ValueTask<JournalHead> GetHeadAsync(CancellationToken cancellationToken);

    /// <summary>Returns up to <paramref name="maxCount"/> events in sequence order, starting at <paramref name="from"/>.</summary>
    ValueTask<IReadOnlyList<JournalEvent>> ReadAsync(Seq from, int maxCount, CancellationToken cancellationToken);

    /// <summary>Returns up to <paramref name="maxCount"/> events of one stream, starting after stream version <paramref name="after"/>.</summary>
    ValueTask<IReadOnlyList<JournalEvent>> ReadStreamAsync(
        StreamId stream,
        StreamVersion after,
        int maxCount,
        CancellationToken cancellationToken);

    /// <summary>Returns the number of events in <paramref name="stream"/>.</summary>
    ValueTask<StreamVersion> GetStreamVersionAsync(StreamId stream, CancellationToken cancellationToken);

    /// <summary>
    /// Returns where a memory document stands, <c>workspace/&lt;wsp_id&gt;</c> or <c>user</c>; null before its first
    /// write (P4.4 contract 4; plan revision 38, S3).
    /// </summary>
    ValueTask<MemoryHead?> FindMemoryHeadAsync(string scopeKey, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="reference"/> (P4.4 contract 3) resolves in <paramref name="session"/>, by the journal's
    /// own rules: the form of a <c>file:</c> reference, and that the artifact, receipt, verification or episode named
    /// is the session's. Whether a file hashes to its digest is not the journal's to know.
    /// </summary>
    ValueTask<bool> ResolvesAsync(string reference, SessionId session, CancellationToken cancellationToken);

    /// <summary>The closed episodes of every session of <paramref name="workspace"/>, oldest closed first (P4.4 contract 5; plan revision 38, S4).</summary>
    ValueTask<IReadOnlyList<ClosedEpisode>> ListClosedEpisodesAsync(WorkspaceId workspace, CancellationToken cancellationToken);
}
