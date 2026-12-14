using System.Text;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The shaped form of a command's output read as a stream, never held whole (2026-12-11): a kept output may be 64 MiB, and the Host
/// must stay small while a command prints a gigabyte. What the form shows is kept as the stream passes: the first
/// <see cref="ShapedText.HeadLines"/> lines, the last <see cref="ShapedText.TailLines"/>, the last lines that signal a failure, and for a
/// text of one or two lines its first and last characters. The words are those <see cref="ShapedText.For(StubSource)"/> gives the whole
/// text, for the tools whose map holds only signal lines (<c>shell</c>, <c>job</c>, <c>check</c>).
/// </summary>
internal sealed class ShapedStream
{
    /// <summary>How much of a line is kept: far more than the <see cref="ShapedText.LineUnits"/> a line shows.</summary>
    public const int KeptUnits = 4_096;

    // The signal lines that can be in the map: its lines lie before the tail, so the last of them are among the last MapLines + TailLines
    // signal lines; those of the head, older than any of the map's, are left out when the map is chosen.
    private const int KeptSignals = ShapedText.MapLines + ShapedText.TailLines;

    // The longest signal word, less one: what a line's part before a read carries into the next part, so no word is missed at the seam.
    private const int Carry = 8;

    // A text of fewer than three lines is shown by its start and end; one this short is kept whole for it.
    private const int WholeUnits = 64 * 1024;

    // How many of the first bytes say which encoding the output is in.
    private const int Sniffed = 4096;

    private readonly List<string> _head = [];
    private readonly Queue<(int Index, string Line)> _tail = new();
    private readonly Queue<(int Index, string Line)> _signals = new();
    private readonly StringBuilder _line = new();
    private readonly StringBuilder _start = new();
    private readonly char[] _end = new char[ShapedText.TailUnits];
    private string _carry = string.Empty;
    private bool _signal;
    private int _returns;
    private int _index;
    private long _units;
    private char _last;

    private ShapedStream()
    {
    }

    /// <summary>The shaped form of <paramref name="content"/>, UTF-8 as a command writes it, read once.</summary>
    public static async Task<string> ForAsync(StubSource source, Stream content, CancellationToken cancellationToken)
    {
        var shaped = new ShapedStream();
        byte[] bytes = new byte[64 * 1024];
        char[] chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];

        // The first bytes say what the output is written in: UTF-8, or UTF-16 as some Windows programs write it (2026-12-11).
        int read = 0;
        int more;
        while (read < Sniffed && (more = await content.ReadAsync(bytes.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
        {
            read += more;
        }

        Decoder decoder = Domain.Tools.OutputText.Of(bytes.AsSpan(0, read), out int preamble).GetDecoder();
        shaped.Add(chars.AsSpan(0, decoder.GetChars(bytes, preamble, read - preamble, chars, 0, flush: false)));
        while ((read = await content.ReadAsync(bytes, cancellationToken).ConfigureAwait(false)) > 0)
        {
            shaped.Add(chars.AsSpan(0, decoder.GetChars(bytes, 0, read, chars, 0, flush: false)));
        }

        shaped.Add(chars.AsSpan(0, decoder.GetChars(bytes, 0, 0, chars, 0, flush: true)));
        return shaped.Form(source);
    }

    private void Add(ReadOnlySpan<char> chars)
    {
        Remember(chars);
        while (chars.Length > 0)
        {
            int end = chars.IndexOf('\n');
            ReadOnlySpan<char> part = end < 0 ? chars : chars[..end];
            Part(part);
            if (end < 0)
            {
                return;
            }

            EndLine();
            chars = chars[(end + 1)..];
        }
    }

    /// <summary>Keeps the start and the end of the text by characters, for a text of one or two lines.</summary>
    private void Remember(ReadOnlySpan<char> chars)
    {
        foreach (char one in chars)
        {
            if (_start.Length < WholeUnits)
            {
                _start.Append(one);
            }

            _end[_units % _end.Length] = one;
            _units++;
            _last = one;
        }
    }

    /// <summary>A part of the line being read.</summary>
    private void Part(ReadOnlySpan<char> part)
    {
        if (!_signal && part.Length > 0)
        {
            string seen = _carry + part.ToString();
            _signal = ShapedText.Signals(seen);
            _carry = seen.Length > Carry ? seen[^Carry..] : seen;
        }

        // What a terminal shows last of the line (OutputText.Overwritten): text after carriage returns writes over what came before.
        while (true)
        {
            int cr = part.IndexOf('\r');
            ReadOnlySpan<char> text = cr < 0 ? part : part[..cr];
            if (text.Length > 0)
            {
                if (_returns > 0)
                {
                    _line.Clear();
                    _returns = 0;
                }

                Keep(text);
            }

            if (cr < 0)
            {
                return;
            }

            _returns++;
            part = part[(cr + 1)..];
        }
    }

    private void Keep(ReadOnlySpan<char> text)
    {
        if (_line.Length < KeptUnits)
        {
            _line.Append(text[..Math.Min(text.Length, KeptUnits - _line.Length)]);
        }
    }

    private void EndLine()
    {
        // The carriage returns that end a line stay, as they do in the whole text's lines.
        Keep(new string('\r', _returns));
        _returns = 0;
        string line = _line.ToString();
        if (_head.Count < ShapedText.HeadLines)
        {
            _head.Add(line);
        }

        Keep(_tail, (_index, line), ShapedText.TailLines);
        if (_signal)
        {
            Keep(_signals, (_index, line), KeptSignals);
        }

        _index++;
        _line.Clear();
        _carry = string.Empty;
        _signal = false;
    }

    private static void Keep(Queue<(int Index, string Line)> kept, (int Index, string Line) line, int most)
    {
        kept.Enqueue(line);
        if (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    private string Form(StubSource source)
    {
        // Lines as a read by lines counts them: a final line break ends the last line and starts none.
        if (_units == 0 || _last != '\n')
        {
            EndLine();
        }

        int count = _index;
        // A line may be in the head, the tail and among the signals at once: it is the same line.
        var shown = new Dictionary<int, string>();
        foreach ((int index, string line) in _tail.Concat(_signals).Concat(_head.Select(static (line, index) => (index, line))))
        {
            shown[index] = line;
        }

        return ShapedText.For(source, count, index => shown[index], Map, Text());
    }

    private int[] Map(int from, int to) =>
        ShapedText.Chosen([.. _signals.Select(static one => one.Index).Where(index => index >= from && index < to)], []);

    /// <summary>The text, or for a long one its start and its end: all of it the form of a text of one or two lines can show.</summary>
    private string Text()
    {
        if (_units <= WholeUnits)
        {
            return _start.ToString();
        }

        var end = new StringBuilder(_end.Length);
        for (long at = _units - _end.Length; at < _units; at++)
        {
            end.Append(_end[at % _end.Length]);
        }

        return _start.ToString(0, ShapedText.HeadUnits) + end;
    }
}
