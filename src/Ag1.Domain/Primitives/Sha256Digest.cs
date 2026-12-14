using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Primitives;

/// <summary>
/// A SHA-256 digest held inline (no heap allocation). Text form: <c>sha256:&lt;64 lowercase hex&gt;</c>
/// (design spec §7.11). The default value is 32 zero bytes, which is also the genesis link of the hash chain.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct Sha256Digest
{
    /// <summary>The number of bytes in a digest.</summary>
    public const int ByteLength = 32;

    /// <summary>The number of characters in the text form.</summary>
    public const int TextLength = 71;

    private const string Scheme = "sha256:";

    private readonly ulong _w0;
    private readonly ulong _w1;
    private readonly ulong _w2;
    private readonly ulong _w3;

    /// <summary>Wraps 32 digest bytes.</summary>
    /// <exception cref="ArgumentException">The span is not exactly 32 bytes long.</exception>
    public Sha256Digest(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != ByteLength)
        {
            throw new ArgumentException("A SHA-256 digest is exactly 32 bytes.", nameof(bytes));
        }

        _w0 = BinaryPrimitives.ReadUInt64BigEndian(bytes);
        _w1 = BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]);
        _w2 = BinaryPrimitives.ReadUInt64BigEndian(bytes[16..]);
        _w3 = BinaryPrimitives.ReadUInt64BigEndian(bytes[24..]);
    }

    /// <summary>Thirty-two zero bytes: the <c>prev_hash</c> of the first journal event.</summary>
    public static Sha256Digest Zero => default;

    /// <summary>Whether this is the all-zero digest.</summary>
    public bool IsZero => (_w0 | _w1 | _w2 | _w3) == 0;

    /// <summary>Hashes <paramref name="data"/>.</summary>
    public static Sha256Digest Compute(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[ByteLength];
        SHA256.HashData(data, hash);
        return new Sha256Digest(hash);
    }

    /// <summary>Parses the text form.</summary>
    /// <exception cref="MalformedValueException">The text is not <c>sha256:</c> followed by 64 lowercase hex digits.</exception>
    public static Sha256Digest Parse(string text) =>
        TryParse(text, out Sha256Digest digest)
            ? digest
            : throw new MalformedValueException(ErrorCodes.DigestMalformed, "A digest is 'sha256:' followed by 64 lowercase hex digits.");

    /// <summary>Parses the text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Sha256Digest digest)
    {
        digest = default;
        if (text is null || text.Length != TextLength || !text.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[ByteLength];
        if (!LowerHex.TryDecode(text.AsSpan(Scheme.Length), bytes))
        {
            return false;
        }

        digest = new Sha256Digest(bytes);
        return true;
    }

    /// <summary>Writes the 32 bytes into <paramref name="destination"/>.</summary>
    /// <exception cref="ArgumentException">The destination is shorter than 32 bytes.</exception>
    public void CopyTo(Span<byte> destination)
    {
        if (destination.Length < ByteLength)
        {
            throw new ArgumentException("The destination must hold 32 bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt64BigEndian(destination, _w0);
        BinaryPrimitives.WriteUInt64BigEndian(destination[8..], _w1);
        BinaryPrimitives.WriteUInt64BigEndian(destination[16..], _w2);
        BinaryPrimitives.WriteUInt64BigEndian(destination[24..], _w3);
    }

    /// <summary>Returns the 32 bytes as a new array.</summary>
    public byte[] ToArray()
    {
        byte[] bytes = new byte[ByteLength];
        CopyTo(bytes);
        return bytes;
    }

    /// <summary>Returns <c>sha256:&lt;64 lowercase hex&gt;</c>.</summary>
    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[ByteLength];
        CopyTo(bytes);
        return string.Concat(Scheme, Convert.ToHexStringLower(bytes));
    }
}
