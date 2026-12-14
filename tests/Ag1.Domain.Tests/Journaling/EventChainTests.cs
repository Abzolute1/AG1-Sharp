using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Ids;
using Ag1.Domain.Journaling;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Journaling;

public sealed class EventChainTests
{
    private static readonly ChainedEvent Sample = new(
        Seq: new Seq(7),
        Epoch: new Epoch(2),
        Stream: StreamId.ForSession(new SessionId(1)),
        StreamSeq: 3,
        Type: "op.proposed",
        SchemaVersion: 1,
        OccurredUtc: "2026-01-01T00:00:00.0000000Z",
        PayloadSha256: Sha256Digest.Compute("{}"u8));

    [Fact]
    public void Hash_is_the_documented_concatenation()
    {
        Sha256Digest previous = Sha256Digest.Compute("previous"u8);
        var bytes = new List<byte>();
        bytes.AddRange(previous.ToArray());
        bytes.AddRange(U64(7));
        bytes.AddRange(U32(2));
        bytes.AddRange(Encoding.UTF8.GetBytes("session/ses_00000000000000000000000000000001"));
        bytes.Add(0);
        bytes.AddRange(U64(3));
        bytes.AddRange(Encoding.UTF8.GetBytes("op.proposed"));
        bytes.Add(0);
        bytes.AddRange(U32(1));
        bytes.AddRange(Encoding.UTF8.GetBytes("2026-01-01T00:00:00.0000000Z"));
        bytes.Add(0);
        bytes.AddRange(Sha256Digest.Compute("{}"u8).ToArray());

        Assert.Equal(new Sha256Digest(SHA256.HashData(bytes.ToArray())), EventChain.ComputeHash(previous, Sample));
    }

    [Fact]
    public void The_genesis_link_is_thirty_two_zero_bytes()
    {
        Sha256Digest first = EventChain.ComputeHash(Sha256Digest.Zero, Sample);
        Sha256Digest explicitZero = EventChain.ComputeHash(new Sha256Digest(new byte[32]), Sample);

        Assert.Equal(first, explicitZero);
    }

    [Fact]
    public void Every_covered_field_changes_the_hash()
    {
        Sha256Digest previous = Sha256Digest.Compute("previous"u8);
        Sha256Digest baseline = EventChain.ComputeHash(previous, Sample);
        ChainedEvent[] variants =
        [
            Sample with { Seq = new Seq(8) },
            Sample with { Epoch = new Epoch(3) },
            Sample with { Stream = StreamId.ForSession(new SessionId(2)) },
            Sample with { StreamSeq = 4 },
            Sample with { Type = "op.denied" },
            Sample with { SchemaVersion = 2 },
            Sample with { OccurredUtc = "2026-01-01T00:00:00.0000001Z" },
            Sample with { PayloadSha256 = Sha256Digest.Compute("{ }"u8) },
        ];

        Sha256Digest[] hashes = [.. variants.Select(v => EventChain.ComputeHash(previous, v))];

        Assert.All(hashes, hash => Assert.NotEqual(baseline, hash));
        Assert.Equal(variants.Length, hashes.Distinct().Count());
        Assert.NotEqual(baseline, EventChain.ComputeHash(Sha256Digest.Zero, Sample));
    }

    [Fact]
    public void Text_fields_cannot_bleed_into_each_other()
    {
        Sha256Digest joined = EventChain.ComputeHash(Sha256Digest.Zero, Sample with { Type = "op.proposedx", OccurredUtc = "y" });
        Sha256Digest shifted = EventChain.ComputeHash(Sha256Digest.Zero, Sample with { Type = "op.proposed", OccurredUtc = "xy" });

        Assert.NotEqual(joined, shifted);
    }

    private static byte[] U64(ulong value)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
}
