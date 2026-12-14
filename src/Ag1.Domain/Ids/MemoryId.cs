using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a durable memory entry. Text form: <c>mem_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct MemoryId(UInt128 Value) : ITypedId<MemoryId>
{
    /// <inheritdoc />
    public static string Prefix => "mem";

    /// <inheritdoc />
    public static MemoryId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static MemoryId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static MemoryId Parse(string text) => TypedId.Parse<MemoryId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out MemoryId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
