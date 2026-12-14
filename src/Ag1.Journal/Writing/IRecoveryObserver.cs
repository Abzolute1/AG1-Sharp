namespace Ag1.Journal.Writing;

/// <summary>
/// Told when the recovery transaction is about to commit (design spec §7.4; AC-1.15 and AC-1.24, revision 11). The
/// product passes none. A test passes one that throws, to show that a failure inside the transaction leaves the
/// journal as it was.
/// </summary>
internal interface IRecoveryObserver
{
    /// <summary>Called inside the recovery transaction, immediately before it commits; a throw aborts recovery.</summary>
    void BeforeCommit();
}
