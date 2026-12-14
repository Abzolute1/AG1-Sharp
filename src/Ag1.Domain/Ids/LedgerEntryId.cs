using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Ids;

/// <summary>Identifies a reduction-ledger entry. Text form: <c>led_&lt;32 lowercase hex&gt;</c>.</summary>
public readonly record struct LedgerEntryId(UInt128 Value) : ITypedId<LedgerEntryId>
{
    /// <inheritdoc />
    public static string Prefix => "led";

    /// <inheritdoc />
    public static LedgerEntryId FromValue(UInt128 value) => new(value);

    /// <summary>Draws a new identifier from <paramref name="source"/>.</summary>
    public static LedgerEntryId New(IIdSource source) => new(source.Next());

    /// <summary>Parses the text form; throws <see cref="Errors.MalformedValueException"/> when it is malformed.</summary>
    public static LedgerEntryId Parse(string text) => TypedId.Parse<LedgerEntryId>(text);

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out LedgerEntryId id) => TypedId.TryParse(text, out id);

    /// <inheritdoc />
    public override string ToString() => TypedId.Format(this);
}
