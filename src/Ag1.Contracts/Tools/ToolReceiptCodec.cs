using System.Text.Json;
using Ag1.Contracts.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Tools;

/// <summary>
/// The one byte form of a receipt: AG1-CJ1. Its SHA-256 is the result digest that the journal records, so a
/// receipt read back from the blob store is checked against the event that names it.
/// </summary>
public static class ToolReceiptCodec
{
    /// <summary>The canonical bytes of <paramref name="receipt"/>.</summary>
    /// <exception cref="ToolException">The receipt is malformed or larger than one canonical document may be.</exception>
    public static byte[] Encode(ToolReceipt receipt)
    {
        Validate(receipt);
        try
        {
            return CanonicalJson.Canonicalize(JsonSerializer.SerializeToUtf8Bytes(receipt, ToolsJsonContext.Default.ToolReceipt));
        }
        catch (CanonicalJsonException error)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The receipt cannot be written in canonical form.", error);
        }
    }

    /// <summary>The digest of a receipt's canonical bytes.</summary>
    public static Sha256Digest Digest(ReadOnlySpan<byte> canonicalReceipt) => Sha256Digest.Compute(canonicalReceipt);

    /// <summary>Reads a receipt from bytes that must be its canonical form.</summary>
    /// <exception cref="ToolException">The bytes are not a well-formed receipt in canonical form.</exception>
    public static ToolReceipt Decode(ReadOnlySpan<byte> canonicalReceipt)
    {
        if (!CanonicalJson.IsCanonical(canonicalReceipt))
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The receipt is not canonical JSON.");
        }

        ToolReceipt receipt;
        try
        {
            receipt = JsonSerializer.Deserialize(canonicalReceipt, ToolsJsonContext.Default.ToolReceipt)
                ?? throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The receipt is null.");
        }
        catch (JsonException error)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The receipt does not match its schema.", error);
        }

        Validate(receipt);
        return receipt;
    }

    private static void Validate(ToolReceipt receipt)
    {
        bool streamsOk = receipt.Streams.All(static stream => stream.Name.Length is > 0 and <= 32 && stream.Bytes >= 0)
            && receipt.Streams.Select(static stream => stream.Name).Distinct(StringComparer.Ordinal).Count() == receipt.Streams.Count;
        if (string.IsNullOrEmpty(receipt.Tool)
            || receipt.Effect is not (EffectCertainty.None or EffectCertainty.Committed)
            || receipt.Data.ValueKind != JsonValueKind.Object
            || receipt.Error is { Code.Length: 0 }
            || !streamsOk)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The receipt is not well-formed.");
        }
    }
}
