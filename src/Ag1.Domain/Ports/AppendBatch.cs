using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>
/// One atomic append: every event commits or none does (design spec §7.3.2). A batch names one stream and the
/// version it expects that stream to have.
/// </summary>
/// <param name="Stream">The stream every event of the batch belongs to.</param>
/// <param name="Expected">The stream version the caller last observed.</param>
/// <param name="Events">The events, in order. Must not be empty.</param>
public sealed record AppendBatch(StreamId Stream, StreamVersion Expected, IReadOnlyList<NewEvent> Events);
