using Ag1.Journal.Storage;

namespace Ag1.Journal.Writing;

/// <summary>
/// A query for the journal task, which runs it on its read-only connection once the write batch it was taken with has
/// committed (design spec CO-6, revision 11). A read is answered even after the writer has faulted.
/// </summary>
internal abstract class ReadRequest : WriterRequest
{
    private protected ReadRequest()
    {
    }

    /// <summary>Runs the query and answers the request; it never throws.</summary>
    public abstract void Run(JournalTables tables);
}
