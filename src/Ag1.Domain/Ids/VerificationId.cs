using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a verifier run. Text form: <c>vrf_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct VerificationId(UInt128 Value) : ITypedId<VerificationId>
{
    /// <inheritdoc />
    public static string Prefix => "vrf";

    /// <inheritdoc />
    public static VerificationId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static VerificationId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static VerificationId Parse(string text) => TypedId.Parse<VerificationId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out VerificationId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
