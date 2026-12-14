using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a background job. Text form: <c>job_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct JobId(UInt128 Value) : ITypedId<JobId>
{
    /// <inheritdoc />
    public static string Prefix => "job";

    /// <inheritdoc />
    public static JobId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static JobId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static JobId Parse(string text) => TypedId.Parse<JobId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out JobId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
