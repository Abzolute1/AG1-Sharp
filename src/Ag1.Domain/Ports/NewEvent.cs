using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// An event offered to the journal. The writer assigns its sequence numbers, epoch, timestamp and hashes; the
/// caller supplies only identity, type and the canonical payload.
/// </summary>
/// <param name="Id">The event's unique identifier.</param>
/// <param name="Type">The registered event type name, for example <c>op.proposed</c>.</param>
/// <param name="SchemaVersion">The payload schema version.</param>
/// <param name="Payload">The payload as AG1-CJ1 canonical JSON.</param>
public sealed record NewEvent(EventId Id, string Type, int SchemaVersion, ReadOnlyMemory<byte> Payload)
{
    /// <summary>The event that caused this one, when there is one.</summary>
    public EventId? CausationId { get; init; }

    /// <summary>A free-form correlation key (for example a turn id), when there is one.</summary>
    public string? CorrelationId { get; init; }
}
