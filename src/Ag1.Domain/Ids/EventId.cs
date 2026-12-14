using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a journal event. Text form: <c>evt_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct EventId(UInt128 Value) : ITypedId<EventId>
{
    /// <inheritdoc />
    public static string Prefix => "evt";

    /// <inheritdoc />
    public static EventId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static EventId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static EventId Parse(string text) => TypedId.Parse<EventId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out EventId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
