using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies an approval request. Text form: <c>apr_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct ApprovalId(UInt128 Value) : ITypedId<ApprovalId>
{
    /// <inheritdoc />
    public static string Prefix => "apr";

    /// <inheritdoc />
    public static ApprovalId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static ApprovalId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static ApprovalId Parse(string text) => TypedId.Parse<ApprovalId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ApprovalId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
