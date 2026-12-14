using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a summarising compaction (P4.4 contract 13). Text form: <c>cpt_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct CompactionId(UInt128 Value) : ITypedId<CompactionId>
{
    /// <inheritdoc />
    public static string Prefix => "cpt";

    /// <inheritdoc />
    public static CompactionId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static CompactionId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static CompactionId Parse(string text) => TypedId.Parse<CompactionId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out CompactionId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
