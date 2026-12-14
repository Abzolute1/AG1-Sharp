using Ag1.Journal.Storage;

namespace Ag1.Journal.Writing;

/// <summary>
/// The journal's seams (AC-1.24, revision 11; audit J4): how a writer holds its journal, what is told before recovery
/// commits, and what is told before each projection rule runs. The product uses <see cref="Product"/>; the switches
/// tests build live with the tests.
/// </summary>
/// <param name="Lock">How the writer holds the journal.</param>
/// <param name="Recovery">Told before the recovery transaction commits; null in the product.</param>
/// <param name="Append">Told before each projection rule runs; null in the product.</param>
internal sealed record WriterSeams(IJournalLock Lock, IRecoveryObserver? Recovery = null, IAppendObserver? Append = null)
{
    /// <summary>The product's: the file lock, and nothing told.</summary>
    public static WriterSeams Product { get; } = new(FileJournalLock.Instance);
}
