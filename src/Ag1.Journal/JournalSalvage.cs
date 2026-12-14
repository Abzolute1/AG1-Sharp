using Ag1.Domain.Primitives;

namespace Ag1.Journal;

/// <summary>What <see cref="SqliteJournal.Salvage"/> did to a journal directory (audit J1).</summary>
/// <param name="Salvaged">Whether a new journal replaced the damaged one; false when the journal verified and nothing changed.</param>
/// <param name="EventsKept">How many events the journal holds now, each exactly as it was stored.</param>
/// <param name="EventsRecorded">The head the damaged journal recorded, when it could still be read.</param>
/// <param name="FirstBadSeq">The first event that could not be kept, when an event was the problem.</param>
/// <param name="Problem">Why the journal was damaged: the first failure verification found, with its code.</param>
/// <param name="DamagedCopy">Where the damaged database was moved, in the journal's <c>backups</c> folder.</param>
public sealed record JournalSalvage(bool Salvaged, long EventsKept, long? EventsRecorded, Seq? FirstBadSeq, string? Problem, string? DamagedCopy)
{
    /// <summary>How many blobs are indexed in the new journal: those whose file is present and holds its digest's bytes.</summary>
    public int BlobsIndexed { get; init; }

    /// <summary>How many indexed blobs were left out because their file is missing or damaged.</summary>
    public int BlobsLost { get; init; }

    /// <summary>How many of the vault's stored values were kept.</summary>
    public int SecretsKept { get; init; }

    /// <summary>Whether the vault's stored values could not be read: each must be set again.</summary>
    public bool SecretsLost { get; init; }
}
