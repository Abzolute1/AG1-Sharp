using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a plan submitted for a goal (P4.4 contract 16). Text form: <c>pln_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct PlanId(UInt128 Value) : ITypedId<PlanId>
{
    /// <inheritdoc />
    public static string Prefix => "pln";

    /// <inheritdoc />
    public static PlanId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static PlanId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static PlanId Parse(string text) => TypedId.Parse<PlanId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out PlanId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
