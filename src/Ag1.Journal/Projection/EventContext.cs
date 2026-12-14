using Ag1.Domain.Primitives;

namespace Ag1.Journal.Projection;

/// <summary>What a projection rule knows about the event it is applying besides its payload.</summary>
/// <param name="Seq">The sequence number the event has or will have.</param>
/// <param name="Epoch">The writer epoch of the event.</param>
/// <param name="OccurredUtc">The time the writer stamped on the event; every expiry is judged against it.</param>
/// <param name="Stream">The stream the event belongs to.</param>
/// <param name="Batch">The single-use consumptions made earlier in the same batch.</param>
/// <param name="StreamVersion">The version the event has or will have on its stream: its position in the stream, from 1.</param>
/// <param name="Replaying">
/// True when stored events are being re-applied to rebuild projections. Batch boundaries are not stored, so the
/// same-batch rules are replaced by a check that the consumption they require did happen.
/// </param>
internal readonly record struct EventContext(
    Seq Seq,
    Epoch Epoch,
    DateTimeOffset OccurredUtc,
    StreamId Stream,
    BatchScope Batch,
    long StreamVersion,
    bool Replaying);
