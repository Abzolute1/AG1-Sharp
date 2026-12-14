using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a capability grant. Text form: <c>cap_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct CapabilityId(UInt128 Value) : ITypedId<CapabilityId>
{
    /// <inheritdoc />
    public static string Prefix => "cap";

    /// <inheritdoc />
    public static CapabilityId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static CapabilityId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static CapabilityId Parse(string text) => TypedId.Parse<CapabilityId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out CapabilityId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
