using Ag1.Contracts.Events;

namespace Ag1.Journal.Writing;

/// <summary>
/// Told of each event inside the append transaction, immediately before its projection rule runs (audit J4). The
/// product passes none. A test passes one that throws, to show what a rule that fails unexpectedly, or a storage
/// failure in the middle of a request, does to that request, to the others of its transaction and to the writer.
/// </summary>
internal interface IAppendObserver
{
    /// <summary>Called before the projection rule of <paramref name="payload"/> runs; a throw is what that rule would throw.</summary>
    void Applying(EventPayload payload);
}
