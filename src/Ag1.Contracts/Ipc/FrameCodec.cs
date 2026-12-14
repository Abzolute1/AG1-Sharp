using System.Buffers.Binary;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The frame of both IPC channels (design spec §7.5): a 12-byte header - magic <c>AG1S</c>, version 1, flags 0,
/// two reserved zero bytes, payload length as unsigned little-endian - followed by 1 to 16,777,216 payload bytes.
/// Anything else is a <see cref="FrameProtocolException"/>.
/// </summary>
public static class FrameCodec
{
    /// <summary>The length of the header.</summary>
    public const int HeaderLength = 12;

    /// <summary>The largest payload, 16 MiB.</summary>
    public const int MaxPayloadLength = 16 * 1024 * 1024;

    /// <summary>The first buffer a payload is read into; it doubles as the bytes arrive (audit 2026-12-02, P14).</summary>
    public const int FirstChunk = 64 * 1024;

    /// <summary>The frame format version.</summary>
    public const byte Version = 1;

    private static ReadOnlySpan<byte> Magic => "AG1S"u8;

    /// <summary>Returns header and payload as one buffer.</summary>
    /// <exception cref="ArgumentException">The payload is empty or longer than 16 MiB.</exception>
    public static byte[] Encode(ReadOnlySpan<byte> payload)
    {
        byte[] frame = new byte[HeaderLength + payload.Length];
        WriteHeader(frame, payload.Length);
        payload.CopyTo(frame.AsSpan(HeaderLength));
        return frame;
    }

    /// <summary>Writes the header for a payload of <paramref name="payloadLength"/> bytes.</summary>
    /// <exception cref="ArgumentException">The length is outside 1 … 16 MiB or the destination is too short.</exception>
    public static void WriteHeader(Span<byte> destination, int payloadLength)
    {
        if (payloadLength is < 1 or > MaxPayloadLength)
        {
            throw new ArgumentException("A frame carries 1 to 16,777,216 payload bytes.", nameof(payloadLength));
        }

        if (destination.Length < HeaderLength)
        {
            throw new ArgumentException("The destination must hold the 12-byte header.", nameof(destination));
        }

        Magic.CopyTo(destination);
        destination[4] = Version;
        destination[5] = 0;
        destination[6] = 0;
        destination[7] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], (uint)payloadLength);
    }

    /// <summary>Validates a complete header and returns the payload length it announces.</summary>
    /// <exception cref="FrameProtocolException">The header breaks a rule.</exception>
    public static int ReadHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length != HeaderLength)
        {
            throw new FrameProtocolException("A frame header is exactly 12 bytes.");
        }

        if (!header[..4].SequenceEqual(Magic))
        {
            throw new FrameProtocolException("The frame does not start with the magic 'AG1S'.");
        }

        if (header[4] != Version)
        {
            throw new FrameProtocolException($"Frame version {header[4]} is not supported.");
        }

        if (header[5] != 0)
        {
            throw new FrameProtocolException("The frame flags must be zero.");
        }

        if (header[6] != 0 || header[7] != 0)
        {
            throw new FrameProtocolException("The reserved frame bytes must be zero.");
        }

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        if (length is 0 or > MaxPayloadLength)
        {
            throw new FrameProtocolException($"A payload length of {length} is outside 1 to 16,777,216.");
        }

        return (int)length;
    }

    /// <summary>Decodes a buffer that must hold exactly one frame and returns its payload.</summary>
    /// <exception cref="FrameProtocolException">The buffer is truncated, has trailing bytes, or its header breaks a rule.</exception>
    public static ReadOnlySpan<byte> DecodeSingle(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < HeaderLength)
        {
            throw new FrameProtocolException("The frame ends inside its header.");
        }

        int length = ReadHeader(frame[..HeaderLength]);
        int available = frame.Length - HeaderLength;
        if (available < length)
        {
            throw new FrameProtocolException("The frame ends inside its payload.");
        }

        if (available > length)
        {
            throw new FrameProtocolException("There are bytes after the end of the frame.");
        }

        return frame[HeaderLength..];
    }

    /// <summary>Writes one frame to <paramref name="stream"/>.</summary>
    public static async ValueTask WriteFrameAsync(Stream stream, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        byte[] frame = Encode(payload.Span);
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one frame from <paramref name="stream"/>, however the bytes are split across reads. Returns null when
    /// the stream ends cleanly before a frame begins.
    /// </summary>
    /// <exception cref="FrameProtocolException">The stream ends inside a frame, or the header breaks a rule.</exception>
    public static ValueTask<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken) =>
        ReadFrameAsync(stream, MaxPayloadLength, cancellationToken);

    /// <summary>
    /// Reads one frame of at most <paramref name="maxPayload"/> payload bytes (audit 2026-12-02, P14). The payload's buffer grows with
    /// the bytes that arrive, from <see cref="FirstChunk"/>, never from what the header announces: a header alone cannot make the
    /// reader hold 16 MiB. Before a handshake the caller passes a small limit.
    /// </summary>
    /// <exception cref="FrameProtocolException">The stream ends inside a frame, the header breaks a rule, or the payload is over the limit.</exception>
    public static async ValueTask<byte[]?> ReadFrameAsync(Stream stream, int maxPayload, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderLength];
        int headerBytes = await stream.ReadAtLeastAsync(header, HeaderLength, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (headerBytes == 0)
        {
            return null;
        }

        if (headerBytes < HeaderLength)
        {
            throw new FrameProtocolException("The stream ended inside a frame header.");
        }

        int length = ReadHeader(header);
        if (length > maxPayload)
        {
            throw new FrameProtocolException($"A payload of {length} bytes is over the {maxPayload} accepted here.");
        }

        byte[] payload = new byte[Math.Min(length, FirstChunk)];
        int received = 0;
        while (received < length)
        {
            if (received == payload.Length)
            {
                Array.Resize(ref payload, (int)Math.Min(length, (long)payload.Length * 2));
            }

            int read = await stream.ReadAsync(payload.AsMemory(received), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new FrameProtocolException("The stream ended inside a frame payload.");
            }

            received += read;
        }

        return payload;
    }
}
