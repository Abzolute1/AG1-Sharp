using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a side-effecting operation. Text form: <c>opn_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct OperationId(UInt128 Value) : ITypedId<OperationId>
{
    /// <inheritdoc />
    public static string Prefix => "opn";

    /// <inheritdoc />
    public static OperationId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static OperationId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static OperationId Parse(string text) => TypedId.Parse<OperationId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out OperationId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
