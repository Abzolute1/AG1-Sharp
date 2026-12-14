using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>operations</c> projection.</summary>
public sealed record OperationRow(
    OperationId OperationId,
    SessionId SessionId,
    string Kind,
    Sha256Digest IdempotencyKey,
    OperationState State,
    EffectCertainty Effect,
    Sha256Digest ActionDigest,
    Sha256Digest? ResultDigest,
    Epoch EpochCreated,
    Epoch? EpochStarted,
    Seq ProposedSeq,
    Seq LastSeq);
