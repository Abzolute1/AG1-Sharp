using System.Buffers;
using System.Globalization;
using System.Text;

namespace Ag1.Tools.Text;

/// <summary>
/// Picks a range of lines out of a file that is fed to it in pieces, so a file of any size is read in one pass
/// with bounded memory (design spec §7.7 PA-8). Lines are numbered from 1 and end at a line feed; a carriage
/// return before it is not part of the line.
/// </summary>
public sealed class LineWindow
{
    /// <summary>The most bytes of one line that are kept; the rest of a longer line is dropped and the result says so.</summary>
    public const int MaxLineBytes = 4 * 1024;

    private readonly int _first;
    private readonly int _last;
    private readonly int _budgetBytes;
    private readonly ArrayBufferWriter<byte> _line = new(256);
    private readonly StringBuilder _text = new();
    private int _textBytes;
    private long _lineBytes;
    private bool _lineOpen;
    private int _total;
    private int _kept;
    private bool _full;
    private bool _cut;

    /// <summary>Creates a window of at most <paramref name="maxLines"/> lines starting at <paramref name="firstLine"/>, whose text takes at most <paramref name="budgetBytes"/> bytes.</summary>
    public LineWindow(int firstLine, int maxLines, int budgetBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(firstLine, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLines, 1);
        _first = firstLine;
        _last = (int)Math.Min((long)firstLine + maxLines - 1, int.MaxValue);
        _budgetBytes = budgetBytes;
    }

    /// <summary>Takes the next piece of the file.</summary>
    public void Add(ReadOnlySpan<byte> chunk)
    {
        while (!chunk.IsEmpty)
        {
            int feed = chunk.IndexOf((byte)'\n');
            ReadOnlySpan<byte> part = feed < 0 ? chunk : chunk[..feed];
            Append(part);
            if (feed < 0)
            {
                return;
            }

            EndLine();
            chunk = chunk[(feed + 1)..];
        }
    }

    /// <summary>Ends the file and returns what was kept.</summary>
    public LineWindowResult Complete()
    {
        if (_lineOpen)
        {
            EndLine();
        }

        int lastKept = _first + _kept - 1;
        bool more = _kept > 0 ? _total > lastKept : _total >= _first;
        return new LineWindowResult(
            _text.ToString(),
            _kept == 0 ? 0 : _first,
            _kept,
            _total,
            _cut || (_full && more),
            more ? (_kept == 0 ? _first : lastKept + 1) : null);
    }

    private void Append(ReadOnlySpan<byte> part)
    {
        if (part.IsEmpty)
        {
            return;
        }

        _lineOpen = true;
        _lineBytes += part.Length;
        int room = MaxLineBytes - _line.WrittenCount;
        if (room > 0 && InRange(_total + 1))
        {
            _line.Write(part[..Math.Min(room, part.Length)]);
        }
    }

    private void EndLine()
    {
        _total++;
        if (InRange(_total) && !_full)
        {
            Keep();
        }

        _line.Clear();
        _lineBytes = 0;
        _lineOpen = false;
    }

    private bool InRange(int number) => number >= _first && number <= _last;

    private void Keep()
    {
        ReadOnlySpan<byte> bytes = _line.WrittenSpan;
        bool carriageReturn = _lineBytes <= MaxLineBytes && bytes.EndsWith("\r"u8);
        string content = TextFile.DecodeUtf8ForDisplay(carriageReturn ? bytes[..^1] : bytes);
        bool tooLong = _lineBytes > MaxLineBytes;
        string line = string.Create(CultureInfo.InvariantCulture, $"{_total,6}\t{content}{(tooLong ? $" … [line cut: {_lineBytes} bytes]" : string.Empty)}\n");
        int size = Encoding.UTF8.GetByteCount(line);
        if (_textBytes + size > _budgetBytes)
        {
            _full = true;
            return;
        }

        _text.Append(line);
        _textBytes += size;
        _kept++;
        _cut |= tooLong;
    }
}
