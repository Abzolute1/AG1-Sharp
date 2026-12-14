using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Journal;

/// <summary>The result of verifying a journal directory.</summary>
/// <param name="IsValid">Whether every check passed.</param>
/// <param name="EventCount">How many events were examined before verification stopped.</param>
/// <param name="HeadSeq">The head sequence number recorded in the journal.</param>
/// <param name="Epoch">The current writer epoch recorded in the journal.</param>
/// <param name="BlobCount">How many indexed blobs were examined.</param>
/// <param name="OrphanBlobs">Blob files that have no index row. They are ignored by the journal and reported here.</param>
public sealed record JournalVerification(
    bool IsValid,
    long EventCount,
    Seq HeadSeq,
    Epoch Epoch,
    long BlobCount,
    IReadOnlyList<string> OrphanBlobs)
{
    /// <summary>The error code of the first failure; null when the journal is valid.</summary>
    public ErrorCode? FailureCode { get; init; }

    /// <summary>The first event that failed, when the failure is tied to one.</summary>
    public Seq? FirstBadSeq { get; init; }

    /// <summary>A description of the first failure.</summary>
    public string? Detail { get; init; }
}
