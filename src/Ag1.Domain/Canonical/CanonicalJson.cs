using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Unicode;

namespace Ag1.Domain.Canonical;

/// <summary>
/// AG1-CJ1 canonical JSON (design spec §7.11): the one byte representation used for every digest input and
/// every stored journal payload. Members are sorted by UTF-16 code units, whitespace is removed, strings are
/// re-escaped minimally and number tokens are copied byte for byte.
/// </summary>
public static class CanonicalJson
{
    /// <summary>The largest accepted input, in bytes (1 MiB).</summary>
    public const int MaxInputBytes = 1024 * 1024;

    /// <summary>The deepest accepted nesting of arrays and objects.</summary>
    public const int MaxDepth = 64;

    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    /// <summary>Returns the canonical form of <paramref name="utf8Json"/>.</summary>
    /// <exception cref="CanonicalJsonException">The input breaks rule 1, 2 or 5.</exception>
    public static byte[] Canonicalize(ReadOnlySpan<byte> utf8Json) =>
        TryCanonicalize(utf8Json, out byte[]? canonical, out CanonicalJsonRejection rejection)
            ? canonical
            : throw new CanonicalJsonException(rejection);

    /// <summary>Returns the canonical form of <paramref name="utf8Json"/>, or the reason it was rejected.</summary>
    public static bool TryCanonicalize(
        ReadOnlySpan<byte> utf8Json,
        [NotNullWhen(true)] out byte[]? canonical,
        out CanonicalJsonRejection rejection)
    {
        canonical = null;
        rejection = Precheck(utf8Json);
        if (rejection != CanonicalJsonRejection.None)
        {
            return false;
        }

        using var output = new CanonicalBuffer(utf8Json.Length);
        try
        {
            // The reader's own limit is set above ours so that depth 65 is reported as TooDeep, not as a syntax error.
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = MaxDepth * 2 });
            rejection = reader.Read()
                ? CanonicalValueWriter.Write(ref reader, output, depth: 0)
                : CanonicalJsonRejection.InvalidJson;
            if (rejection == CanonicalJsonRejection.None && reader.Read())
            {
                rejection = CanonicalJsonRejection.InvalidJson;
            }
        }
        catch (JsonException)
        {
            rejection = CanonicalJsonRejection.InvalidJson;
        }

        if (rejection != CanonicalJsonRejection.None)
        {
            return false;
        }

        canonical = output.Written.ToArray();
        return true;
    }

    /// <summary>Whether <paramref name="utf8Json"/> is already in canonical form.</summary>
    public static bool IsCanonical(ReadOnlySpan<byte> utf8Json) =>
        TryCanonicalize(utf8Json, out byte[]? canonical, out _) && utf8Json.SequenceEqual(canonical);

    private static CanonicalJsonRejection Precheck(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length > MaxInputBytes)
        {
            return CanonicalJsonRejection.TooLarge;
        }

        if (utf8Json.StartsWith(ByteOrderMark))
        {
            return CanonicalJsonRejection.ByteOrderMark;
        }

        return Utf8.IsValid(utf8Json) ? CanonicalJsonRejection.None : CanonicalJsonRejection.InvalidUtf8;
    }
}
