using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies an entry of a session's task state (design spec P4.4 contract 2). Text form: <c>ent_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct TaskEntryId(UInt128 Value) : ITypedId<TaskEntryId>
{
    /// <inheritdoc />
    public static string Prefix => "ent";

    /// <inheritdoc />
    public static TaskEntryId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static TaskEntryId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static TaskEntryId Parse(string text) => TypedId.Parse<TaskEntryId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out TaskEntryId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
