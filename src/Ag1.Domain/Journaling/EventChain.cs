using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Journaling;

/// <summary>
/// The journal's hash chain (design spec §7.3.1). Each event's hash covers the previous event's hash and its
/// own header and payload digest, so altering, removing or reordering any stored event breaks every later link.
/// </summary>
public static class EventChain
{
    /// <summary>
    /// <c>SHA-256(prev ‖ u64le(seq) ‖ u32le(epoch) ‖ utf8(stream) ‖ 0x00 ‖ u64le(streamSeq) ‖ utf8(type) ‖ 0x00 ‖
    /// u32le(schemaVer) ‖ utf8(occurredUtc) ‖ 0x00 ‖ payloadSha256)</c>.
    /// </summary>
    public static Sha256Digest ComputeHash(Sha256Digest previous, in ChainedEvent chained)
    {
        Span<byte> word = stackalloc byte[Sha256Digest.ByteLength];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        previous.CopyTo(word);
        hash.AppendData(word);

        BinaryPrimitives.WriteUInt64LittleEndian(word, (ulong)chained.Seq.Value);
        hash.AppendData(word[..8]);
        BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)chained.Epoch.Value);
        hash.AppendData(word[..4]);

        AppendText(hash, chained.Stream.Value);
        BinaryPrimitives.WriteUInt64LittleEndian(word, (ulong)chained.StreamSeq);
        hash.AppendData(word[..8]);

        AppendText(hash, chained.Type);
        BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)chained.SchemaVersion);
        hash.AppendData(word[..4]);

        AppendText(hash, chained.OccurredUtc);
        chained.PayloadSha256.CopyTo(word);
        hash.AppendData(word);

        hash.GetHashAndReset(word);
        return new Sha256Digest(word);
    }

    private static void AppendText(IncrementalHash hash, string text)
    {
        hash.AppendData(Encoding.UTF8.GetBytes(text));
        hash.AppendData([0]);
    }
}
