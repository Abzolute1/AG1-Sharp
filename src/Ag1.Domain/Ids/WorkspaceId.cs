using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a granted workspace. Text form: <c>wsp_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct WorkspaceId(UInt128 Value) : ITypedId<WorkspaceId>
{
    /// <inheritdoc />
    public static string Prefix => "wsp";

    /// <inheritdoc />
    public static WorkspaceId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static WorkspaceId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static WorkspaceId Parse(string text) => TypedId.Parse<WorkspaceId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out WorkspaceId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
