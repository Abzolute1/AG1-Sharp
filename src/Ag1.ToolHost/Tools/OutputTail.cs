using System.Text;
using Ag1.Domain.Tools;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>Keeps the last bytes of a command's output: what its receipt shows of it (design spec P3.4 contract 8).</summary>
internal sealed class OutputTail(int capacity)
{
    private readonly byte[] _bytes = new byte[capacity];
    private int _start;
    private int _length;
    private long _total;
    private bool _dropped;

    public void Append(ReadOnlySpan<byte> data)
    {
        _total += data.Length;
        if (data.Length >= _bytes.Length)
        {
            _dropped |= data.Length > _bytes.Length || _length > 0;
            data[^_bytes.Length..].CopyTo(_bytes);
            _start = 0;
            _length = _bytes.Length;
            return;
        }

        foreach (byte value in data)
        {
            _bytes[(_start + _length) % _bytes.Length] = value;
            if (_length < _bytes.Length)
            {
                _length++;
            }
            else
            {
                _start = (_start + 1) % _bytes.Length;
                _dropped = true;
            }
        }
    }

    /// <summary>The kept bytes as text. When earlier output was dropped, a character cut in half at the start is left out.</summary>
    public string Text() => Text(ReadOnlySpan<byte>.Empty);

    /// <summary>
    /// The kept bytes as text, in the encoding <paramref name="start"/>, the first bytes of the output, is in (2026-12-11): UTF-16 as
    /// some Windows programs write it, or UTF-8. When earlier output was dropped, a character cut in half at the start is left out.
    /// </summary>
    public string Text(ReadOnlySpan<byte> start)
    {
        byte[] ordered = new byte[_length];
        for (int index = 0; index < _length; index++)
        {
            ordered[index] = _bytes[(_start + index) % _bytes.Length];
        }

        Encoding encoding = OutputText.Of(start.IsEmpty && !_dropped ? ordered : start, out int preamble);
        if (encoding.CodePage != Encoding.UTF8.CodePage)
        {
            // Two bytes to a unit, counted from the output's start; a unit cut in half at the kept start is left out.
            long first = _total - _length;
            int skip = first == 0 ? preamble : (int)(first % 2);
            string text = encoding.GetString(ordered, skip, (ordered.Length - skip) & ~1);
            return _dropped && text.Length > 0 && char.IsLowSurrogate(text[0]) ? text[1..] : text;
        }

        int cut = 0;
        while (_dropped && cut < Math.Min(3, ordered.Length) && (ordered[cut] & 0xC0) == 0x80)
        {
            cut++;
        }

        return TextFile.DecodeUtf8ForDisplay(ordered.AsSpan(cut));
    }
}
