using System.Buffers.Binary;
using System.Text;

namespace Ag1.Host.LocalModels.Gguf;

/// <summary>
/// Reads the little-endian values of a GGUF header from a stream through one buffer of its own, and skips what it does not keep
/// (the tokenizer's hundreds of thousands of strings) without allocating. It never reads past <see cref="Length"/>, so a header
/// that claims more than the file holds ends in a <see cref="GgufException"/>, never in a read of the weights.
/// </summary>
internal sealed class GgufCursor
{
    private const int BufferSize = 1 << 20;

    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[BufferSize];
    private int _start;
    private int _end;
    private long _bufferOrigin;

    /// <summary>A cursor at the start of <paramref name="stream"/>, which holds <paramref name="length"/> bytes.</summary>
    public GgufCursor(Stream stream, long length)
    {
        _stream = stream;
        Length = length;
        _stream.Position = 0;
    }

    /// <summary>The length of the file.</summary>
    public long Length { get; }

    /// <summary>The offset of the next byte to read.</summary>
    public long Position => _bufferOrigin + _start;

    /// <summary>The next byte.</summary>
    public byte U8() => Take(1)[0];

    /// <summary>The next 16-bit unsigned value.</summary>
    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    /// <summary>The next 32-bit unsigned value.</summary>
    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    /// <summary>The next 64-bit unsigned value.</summary>
    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    /// <summary>The next 32-bit float.</summary>
    public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    /// <summary>The next 64-bit float.</summary>
    public double F64() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    /// <summary>The next string: a 64-bit length, then that many bytes of UTF-8, at most <paramref name="maxBytes"/>.</summary>
    public string Text(int maxBytes)
    {
        ulong length = U64();
        if (length > (ulong)maxBytes)
        {
            throw new GgufException($"a text value of {length} bytes is longer than the {maxBytes} a header allows");
        }

        int count = (int)length;
        if (count <= BufferSize)
        {
            return Encoding.UTF8.GetString(Take(count));
        }

        byte[] whole = new byte[count];
        for (int done = 0; done < count;)
        {
            int part = Math.Min(BufferSize, count - done);
            Take(part).CopyTo(whole.AsSpan(done));
            done += part;
        }

        return Encoding.UTF8.GetString(whole);
    }

    /// <summary>Skips the next string without reading its bytes into a string.</summary>
    public void SkipText()
    {
        ulong length = U64();
        if (length > (ulong)(Length - Position))
        {
            throw new GgufException("a text value runs past the end of the file");
        }

        Skip((long)length);
    }

    /// <summary>Moves forward by <paramref name="count"/> bytes.</summary>
    public void Skip(long count)
    {
        if (count < 0 || count > Length - Position)
        {
            throw new GgufException("the header runs past the end of the file");
        }

        if (count <= _end - _start)
        {
            _start += (int)count;
            return;
        }

        long target = Position + count;
        _stream.Position = target;
        _bufferOrigin = target;
        (_start, _end) = (0, 0);
    }

    /// <summary>The next <paramref name="count"/> bytes, at most the buffer's size, read from the file when they are not buffered.</summary>
    private ReadOnlySpan<byte> Take(int count)
    {
        if (_end - _start < count)
        {
            Fill(count);
        }

        ReadOnlySpan<byte> taken = _buffer.AsSpan(_start, count);
        _start += count;
        return taken;
    }

    private void Fill(int count)
    {
        if (count > Length - Position)
        {
            throw new GgufException("the header runs past the end of the file");
        }

        int kept = _end - _start;
        Buffer.BlockCopy(_buffer, _start, _buffer, 0, kept);
        _bufferOrigin += _start;
        (_start, _end) = (0, kept);
        _stream.Position = _bufferOrigin + kept;
        while (_end < count)
        {
            int read = _stream.Read(_buffer, _end, (int)Math.Min(BufferSize - _end, Length - (_bufferOrigin + _end)));
            if (read <= 0)
            {
                throw new GgufException("the file ended inside its header");
            }

            _end += read;
        }
    }
}
