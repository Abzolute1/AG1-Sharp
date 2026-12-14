using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies one model turn. Text form: <c>trn_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct TurnId(UInt128 Value) : ITypedId<TurnId>
{
    /// <inheritdoc />
    public static string Prefix => "trn";

    /// <inheritdoc />
    public static TurnId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static TurnId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static TurnId Parse(string text) => TypedId.Parse<TurnId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out TurnId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
