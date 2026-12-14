using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a reservation of a goal's budget (P4.4 contract 11). Text form: <c>rsv_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct ReservationId(UInt128 Value) : ITypedId<ReservationId>
{
    /// <inheritdoc />
    public static string Prefix => "rsv";

    /// <inheritdoc />
    public static ReservationId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static ReservationId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static ReservationId Parse(string text) => TypedId.Parse<ReservationId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ReservationId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
