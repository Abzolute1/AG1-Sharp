using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a stored artifact. Text form: <c>art_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct ArtifactId(UInt128 Value) : ITypedId<ArtifactId>
{
    /// <inheritdoc />
    public static string Prefix => "art";

    /// <inheritdoc />
    public static ArtifactId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static ArtifactId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static ArtifactId Parse(string text) => TypedId.Parse<ArtifactId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ArtifactId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
