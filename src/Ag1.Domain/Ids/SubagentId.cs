using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a subagent. Text form: <c>sub_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct SubagentId(UInt128 Value) : ITypedId<SubagentId>
{
    /// <inheritdoc />
    public static string Prefix => "sub";

    /// <inheritdoc />
    public static SubagentId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static SubagentId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static SubagentId Parse(string text) => TypedId.Parse<SubagentId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out SubagentId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
