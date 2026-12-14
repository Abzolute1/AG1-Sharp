using System.Buffers;

namespace Ag1.Domain.Canonical;

/// <summary>
/// A growable byte buffer on pooled memory whose written region stays writable, so that the members of an object
/// can be reordered in place after they have been emitted.
/// </summary>
internal sealed class CanonicalBuffer : IDisposable
{
    private byte[] _bytes;
    private int _length;

    public CanonicalBuffer(int initialCapacity)
    {
        _bytes = ArrayPool<byte>.Shared.Rent(Math.Max(initialCapacity, 64));
    }

    public int Length => _length;

    public ReadOnlySpan<byte> Written => _bytes.AsSpan(0, _length);

    public void Append(byte value)
    {
        EnsureFree(1);
        _bytes[_length++] = value;
    }

    public void Append(ReadOnlySpan<byte> value)
    {
        EnsureFree(value.Length);
        value.CopyTo(_bytes.AsSpan(_length));
        _length += value.Length;
    }

    /// <summary>Reserves <paramref name="count"/> bytes at the end and returns them for the caller to fill.</summary>
    public Span<byte> Reserve(int count)
    {
        EnsureFree(count);
        Span<byte> span = _bytes.AsSpan(_length, count);
        _length += count;
        return span;
    }

    /// <summary>Removes the bytes written after <paramref name="length"/>.</summary>
    public void Truncate(int length) => _length = length;

    public Span<byte> Region(int offset, int count) => _bytes.AsSpan(offset, count);

    public void Dispose()
    {
        ArrayPool<byte>.Shared.Return(_bytes);
        _bytes = [];
        _length = 0;
    }

    private void EnsureFree(int count)
    {
        int required = checked(_length + count);
        if (required <= _bytes.Length)
        {
            return;
        }

        byte[] larger = ArrayPool<byte>.Shared.Rent(Math.Max(required, _bytes.Length * 2));
        _bytes.AsSpan(0, _length).CopyTo(larger);
        ArrayPool<byte>.Shared.Return(_bytes);
        _bytes = larger;
    }
}
