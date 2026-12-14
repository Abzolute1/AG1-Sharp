using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies an item of a session's todo list. Text form: <c>tdo_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct TodoItemId(UInt128 Value) : ITypedId<TodoItemId>
{
    /// <inheritdoc />
    public static string Prefix => "tdo";

    /// <inheritdoc />
    public static TodoItemId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static TodoItemId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static TodoItemId Parse(string text) => TypedId.Parse<TodoItemId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out TodoItemId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
