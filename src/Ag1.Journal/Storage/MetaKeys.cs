namespace Ag1.Journal.Storage;

/// <summary>The keys of the <c>meta</c> table (design spec §7.3.1).</summary>
internal static class MetaKeys
{
    public const string JournalId = "journal_id";
    public const string SchemaVersion = "schema_version";
    public const string Epoch = "epoch";
    public const string CreatedUtc = "created_utc";
    public const string HeadSeq = "head_seq";
    public const string HeadHash = "head_hash";

    /// <summary>
    /// The sequence number of the last <c>journal.recovery_completed</c>, written inside the recovery transaction that
    /// appends it (audit J2): where the tail verification of the hash chain starts when the next writer opens, without a
    /// scan of the events. A journal written before the key existed has none; its first open finds the event by type once.
    /// </summary>
    public const string RecoverySeq = "recovery_seq";
}
