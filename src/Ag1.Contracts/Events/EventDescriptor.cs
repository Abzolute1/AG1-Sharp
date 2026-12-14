using System.Text.Json.Serialization.Metadata;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

/// <summary>One row of the event registry: a type name, its payload record and its current schema version.</summary>
public sealed class EventDescriptor
{
    internal EventDescriptor(string type, int schemaVersion, IReadOnlyList<StreamKind> streams, JsonTypeInfo typeInfo)
    {
        Type = type;
        SchemaVersion = schemaVersion;
        Streams = streams;
        TypeInfo = typeInfo;
    }

    /// <summary>The event type name, for example <c>op.proposed</c>.</summary>
    public string Type { get; }

    /// <summary>The schema version this build writes and the highest it reads.</summary>
    public int SchemaVersion { get; }

    /// <summary>The kind of stream this event belongs to.</summary>
    public StreamKind Stream => Streams[0];

    /// <summary>
    /// Every kind of stream the event belongs on (revision 24): one for most; the approval events also on the
    /// policy and workspace streams, where host-control approvals are journaled.
    /// </summary>
    public IReadOnlyList<StreamKind> Streams { get; }

    /// <summary>Whether the event may be appended to, and rebuilt from, a stream of <paramref name="kind"/>.</summary>
    public bool BelongsOn(StreamKind kind) => Streams.Contains(kind);

    /// <summary>The payload record type.</summary>
    public Type PayloadType => TypeInfo.Type;

    internal JsonTypeInfo TypeInfo { get; }
}
