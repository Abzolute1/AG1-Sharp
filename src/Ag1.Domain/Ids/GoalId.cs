using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a goal. Text form: <c>gol_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct GoalId(UInt128 Value) : ITypedId<GoalId>
{
    /// <inheritdoc />
    public static string Prefix => "gol";

    /// <inheritdoc />
    public static GoalId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static GoalId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static GoalId Parse(string text) => TypedId.Parse<GoalId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out GoalId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
