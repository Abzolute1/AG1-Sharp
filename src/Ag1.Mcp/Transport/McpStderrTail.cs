using System.Text;
using Ag1.Domain.Secrets;

namespace Ag1.Mcp.Transport;

/// <summary>
/// What a stdio server writes on stderr (P7.4 contract 2; plan revision 106, design notes C5; audit 2026-12-02
/// T10): read to its end and discarded, except its last bytes, a ring of 4,096 by default, which are decoded and redacted when the
/// owner reads them. Never sent to the model.
/// </summary>
public sealed class McpStderrTail
{
    /// <summary>The bytes kept by default.</summary>
    public const int Capacity = 4096;

    /// <summary>The bytes a live server's ring keeps for the owner (64 KiB).</summary>
    public const int OwnerCapacity = 64 * 1024;

    private readonly byte[] _ring;
    private readonly Lock _gate = new();
    private long _written;

    /// <summary>A ring that keeps the last <paramref name="capacity"/> bytes.</summary>
    public McpStderrTail(int capacity = Capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _ring = new byte[capacity];
    }

    /// <summary>The bytes this ring keeps.</summary>
    public int Size => _ring.Length;

    /// <summary>The bytes written so far, kept or not.</summary>
    public long Written
    {
        get
        {
            lock (_gate)
            {
                return _written;
            }
        }
    }

    /// <summary>Keeps the end of <paramref name="bytes"/>, as much of it as fits with what came before.</summary>
    public void Write(ReadOnlySpan<byte> bytes)
    {
        lock (_gate)
        {
            ReadOnlySpan<byte> kept = bytes.Length > _ring.Length ? bytes[^_ring.Length..] : bytes;
            long start = _written + (bytes.Length - kept.Length);
            for (int at = 0; at < kept.Length; at++)
            {
                _ring[(start + at) % _ring.Length] = kept[at];
            }

            _written += bytes.Length;
        }
    }

    /// <summary>Reads <paramref name="errors"/> to its end, keeping its last bytes.</summary>
    public async Task PumpAsync(Stream errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(errors);
        byte[] buffer = new byte[Capacity];
        int read;
        while ((read = await errors.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            Write(buffer.AsSpan(0, read));
        }
    }

    /// <summary>The kept bytes as text: UTF-8 with a bad byte replaced, then passed through <paramref name="redactor"/>.</summary>
    public string Text(Redactor redactor)
    {
        ArgumentNullException.ThrowIfNull(redactor);
        byte[] ordered;
        lock (_gate)
        {
            if (_written <= _ring.Length)
            {
                ordered = _ring[..(int)_written];
            }
            else
            {
                int start = (int)(_written % _ring.Length);
                ordered = [.. _ring.AsSpan(start), .. _ring.AsSpan(0, start)];
            }
        }

        return redactor.Redact(Encoding.UTF8.GetString(ordered));
    }
}
