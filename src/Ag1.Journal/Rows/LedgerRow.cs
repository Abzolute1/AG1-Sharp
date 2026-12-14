using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>
/// One entry of the <c>context_ledger</c> projection (journal schema 4). Rows are only ever added: the rung a
/// message stands at is the highest among its entries after the session's ledger start.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="MessageSeq">The message, by its position in the session's conversation, counted from 1.</param>
/// <param name="ReducedSeq">The sequence number of the <c>context.reduced</c> event that holds the entry.</param>
/// <param name="Rung">The rung the message moved to.</param>
/// <param name="StubDigest">The digest of what stands in the message's place.</param>
/// <param name="ArtifactId">The artifact that holds what was taken out.</param>
public sealed record LedgerRow(
    SessionId SessionId,
    long MessageSeq,
    Seq ReducedSeq,
    Rung Rung,
    Sha256Digest? StubDigest,
    ArtifactId? ArtifactId);
