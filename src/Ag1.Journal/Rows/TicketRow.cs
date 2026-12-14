using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>tickets</c> projection: the durable record of single use.</summary>
public sealed record TicketRow(
    TicketId TicketId,
    OperationId OperationId,
    Epoch Epoch,
    Sha256Digest ActionDigest,
    DateTimeOffset IssuedUtc,
    DateTimeOffset ExpiresUtc,
    Seq? ConsumedSeq,
    Seq? VoidedSeq);
