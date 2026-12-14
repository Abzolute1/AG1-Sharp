using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a single-use authority ticket. Text form: <c>tkt_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct TicketId(UInt128 Value) : ITypedId<TicketId>
{
    /// <inheritdoc />
    public static string Prefix => "tkt";

    /// <inheritdoc />
    public static TicketId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static TicketId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static TicketId Parse(string text) => TypedId.Parse<TicketId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out TicketId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
