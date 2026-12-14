using System.Buffers.Binary;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Testing.Ipc;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>Frame-level tests (AC-1.19): header layout, limits, and decoding across arbitrary read boundaries.</summary>
public sealed class FrameCodecTests
{
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("{\"v\":1,\"kind\":\"cancel\",\"id\":\"2\"}");

    [Fact]
    public void The_header_is_magic_version_flags_reserved_and_little_endian_length()
    {
        byte[] frame = FrameCodec.Encode(Payload);

        Assert.Equal(12 + Payload.Length, frame.Length);
        Assert.Equal("AG1S"u8.ToArray(), frame[..4]);
        Assert.Equal([1, 0, 0, 0], frame[4..8]);
        Assert.Equal([(byte)Payload.Length, 0, 0, 0], frame[8..12]);
        Assert.Equal(Payload, frame[12..]);
        Assert.Equal(Payload.Length, FrameCodec.ReadHeader(frame.AsSpan(0, 12)));
        Assert.Equal(Payload, FrameCodec.DecodeSingle(frame).ToArray());
    }

    [Fact]
    public void Payload_lengths_of_one_and_sixteen_mebibytes_are_the_limits()
    {
        byte[] header = new byte[12];

        FrameCodec.WriteHeader(header, 1);
        Assert.Equal(1, FrameCodec.ReadHeader(header));
        FrameCodec.WriteHeader(header, FrameCodec.MaxPayloadLength);
        Assert.Equal(16 * 1024 * 1024, FrameCodec.ReadHeader(header));

        Assert.Throws<ArgumentException>(() => FrameCodec.WriteHeader(header, 0));
        Assert.Throws<ArgumentException>(() => FrameCodec.WriteHeader(header, FrameCodec.MaxPayloadLength + 1));
        Assert.Throws<ArgumentException>(static () => FrameCodec.WriteHeader(new byte[11], 1));
        Assert.Throws<ArgumentException>(static () => FrameCodec.Encode([]));
    }

    [Theory]
    [InlineData(0, 0x40)]
    [InlineData(3, 0x54)]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    [InlineData(5, 1)]
    [InlineData(6, 1)]
    [InlineData(7, 1)]
    public void A_wrong_header_byte_is_a_protocol_violation(int index, byte value)
    {
        byte[] frame = FrameCodec.Encode(Payload);
        frame[index] = value;

        FrameProtocolException error = Assert.Throws<FrameProtocolException>(() => FrameCodec.DecodeSingle(frame).ToArray());

        Assert.Equal(ErrorCodes.FrameMalformed, error.Code);
        Assert.Equal("AG1-IPC-001", error.Code.Value);
        Assert.Equal(ErrorClass.Validation, error.Class);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(16_777_217u)]
    [InlineData(0x8000_0000u)]
    [InlineData(uint.MaxValue)]
    public void A_length_outside_the_limits_is_a_protocol_violation(uint length)
    {
        byte[] header = FrameCodec.Encode(Payload)[..12];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), length);

        Assert.Throws<FrameProtocolException>(() => FrameCodec.ReadHeader(header));
    }

    [Fact]
    public void A_header_of_the_wrong_size_is_a_protocol_violation()
    {
        Assert.Throws<FrameProtocolException>(static () => FrameCodec.ReadHeader(new byte[11]));
        Assert.Throws<FrameProtocolException>(static () => FrameCodec.ReadHeader(new byte[13]));
    }

    [Fact]
    public async Task A_frame_split_at_every_byte_boundary_across_two_reads_decodes_identically()
    {
        byte[] frame = FrameCodec.Encode(Payload);

        for (int split = 1; split < frame.Length; split++)
        {
            using var stream = new ChunkedReadStream(frame, split);

            byte[]? payload = await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken);

            Assert.Equal(Payload, payload);
            Assert.Null(await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task A_frame_delivered_one_byte_at_a_time_decodes_identically()
    {
        byte[] frame = FrameCodec.Encode(Payload);
        using var stream = new ChunkedReadStream(frame, [.. Enumerable.Repeat(1, frame.Length)]);

        Assert.Equal(Payload, await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Consecutive_frames_are_read_in_order_and_a_clean_end_yields_null()
    {
        byte[] second = Encoding.UTF8.GetBytes("{\"v\":1,\"kind\":\"cancel\",\"id\":\"3\"}");
        using var stream = new MemoryStream();
        await FrameCodec.WriteFrameAsync(stream, Payload, TestContext.Current.CancellationToken);
        await FrameCodec.WriteFrameAsync(stream, second, TestContext.Current.CancellationToken);
        stream.Position = 0;

        Assert.Equal(Payload, await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
        Assert.Equal(second, await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
        Assert.Null(await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_stream_that_ends_inside_a_frame_is_a_protocol_violation()
    {
        byte[] frame = FrameCodec.Encode(Payload);

        for (int length = 1; length < frame.Length; length++)
        {
            using var stream = new MemoryStream(frame, 0, length);

            await Assert.ThrowsAsync<FrameProtocolException>(async () =>
                await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task A_bad_header_on_a_stream_is_rejected_before_any_payload_is_read()
    {
        byte[] frame = FrameCodec.Encode(Payload);
        frame[0] = 0;
        using var stream = new MemoryStream(frame);

        await Assert.ThrowsAsync<FrameProtocolException>(async () =>
            await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
        Assert.Equal(12, stream.Position);
    }

    [Fact]
    public async Task A_header_that_announces_sixteen_mebibytes_allocates_only_what_arrives()
    {
        // Audit 2026-12-02, P14: the payload's buffer grows with the bytes read, never from the header. A peer that announces the
        // largest frame and sends ten bytes makes the reader hold kilobytes, not 16 MiB. A memory stream completes synchronously,
        // so every allocation of the read is this thread's.
        byte[] header = new byte[FrameCodec.HeaderLength];
        FrameCodec.WriteHeader(header, FrameCodec.MaxPayloadLength);
        using var stream = new MemoryStream([.. header, .. new byte[10]]);
        long before = GC.GetAllocatedBytesForCurrentThread();

        await Assert.ThrowsAsync<FrameProtocolException>(async () => await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1024 * 1024);
    }

    [Fact]
    public async Task A_large_frame_is_read_whole_across_the_growing_buffer()
    {
        byte[] payload = new byte[(3 * FrameCodec.FirstChunk) + 17];
        for (int index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index * 31);
        }

        byte[] frame = FrameCodec.Encode(payload);
        using var stream = new ChunkedReadStream(frame, [.. Enumerable.Repeat(7_919, (frame.Length / 7_919) + 1)]);

        Assert.Equal(payload, await FrameCodec.ReadFrameAsync(stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_frame_over_the_limit_a_reader_sets_is_refused_after_its_header()
    {
        // Before the handshake the Host accepts a hello of at most 64 KiB (P14).
        byte[] frame = FrameCodec.Encode(new byte[(64 * 1024) + 1]);
        using var stream = new MemoryStream(frame);

        FrameProtocolException refused = await Assert.ThrowsAsync<FrameProtocolException>(async () => await FrameCodec.ReadFrameAsync(stream, 64 * 1024, TestContext.Current.CancellationToken));

        Assert.Equal(FrameCodec.HeaderLength, stream.Position);
        Assert.Contains("65537", refused.Message, StringComparison.Ordinal);
    }
}
