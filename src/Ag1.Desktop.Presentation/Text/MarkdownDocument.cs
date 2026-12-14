using System.Text;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// A model's Markdown as it arrives (v11 stage B, audit D1): text is appended chunk by chunk, and only the open tail is read
/// again. Every block before the last line where nothing was open (no list, no quotation, no paragraph) is frozen: it never
/// changes and is never read again. A fence still open at the end takes only the new lines, so a long code block streams
/// at the cost of its chunks. Whatever the chunks, the blocks are those <see cref="MarkdownParser.Parse"/> gives for the
/// whole text. A view binds to <see cref="Blocks"/> and, on <see cref="Changed"/>, redraws from the first block that changed.
/// </summary>
public sealed class MarkdownDocument
{
    private readonly StringBuilder _text = new();
    private readonly List<MarkdownBlock> _blocks = [];
    private int _frozen;
    private int _restart;
    private Streaming? _fence;

    /// <summary>An empty document.</summary>
    public MarkdownDocument()
    {
    }

    /// <summary>A document of <paramref name="text"/>.</summary>
    public MarkdownDocument(string text)
    {
        Update(text);
    }

    /// <summary>Raised after the blocks changed, with the first one that did.</summary>
    public event EventHandler<MarkdownChangedEventArgs>? Changed;

    /// <summary>The blocks of the text so far.</summary>
    public IReadOnlyList<MarkdownBlock> Blocks => _blocks;

    /// <summary>How many of the first blocks are frozen: no later text can change them.</summary>
    public int Frozen => _frozen;

    /// <summary>The text's length.</summary>
    public int Length => _text.Length;

    /// <summary>How many characters have been read in all, for the tests of its cost.</summary>
    internal long Read { get; private set; }

    /// <summary>The text as written.</summary>
    public override string ToString() => _text.ToString();

    /// <summary>Appends <paramref name="text"/> and reads the open tail again.</summary>
    public void Append(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return;
        }

        _text.Append(text);
        if (!InFence())
        {
            Reread(cleared: 0);
        }
    }

    /// <summary>
    /// Makes the text <paramref name="text"/>, as the Host's words of a step say it: what goes on from the text so far is
    /// appended, and any other text replaces it.
    /// </summary>
    public void Update(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length >= _text.Length && Continues(text))
        {
            Append(text[_text.Length..]);
            return;
        }

        _text.Clear();
        _text.Append(text);
        _frozen = 0;
        _restart = 0;
        _fence = null;
        int had = _blocks.Count;
        _blocks.Clear();
        Reread(Math.Max(had, 1));
    }

    private bool Continues(string text)
    {
        int at = 0;
        foreach (ReadOnlyMemory<char> chunk in _text.GetChunks())
        {
            if (!text.AsSpan(at, chunk.Length).SequenceEqual(chunk.Span))
            {
                return false;
            }

            at += chunk.Length;
        }

        return true;
    }

    private void Reread(int cleared)
    {
        _fence = null;
        string tail = _text.ToString(_restart, _text.Length - _restart);
        Read += tail.Length;
        var reader = new MarkdownBlockReader(_restart);
        reader.Read(tail, _restart);
        int restart = reader.Restart;
        reader.Finish();

        int first = _frozen;
        List<(MarkdownBlock Block, int Start)> fresh = reader.Blocks;
        while (first < _blocks.Count && first - _frozen < fresh.Count && _blocks[first].Equals(fresh[first - _frozen].Block))
        {
            first++;
        }

        int had = _blocks.Count;
        if (first < _blocks.Count)
        {
            _blocks.RemoveRange(first, _blocks.Count - first);
        }

        _blocks.AddRange(fresh.Skip(first - _frozen).Select(static block => block.Block));
        _frozen += fresh.Count(block => block.Start < restart);
        _restart = restart;
        Stream(reader.Fence);
        if (cleared > 0 || first < Math.Max(had, _blocks.Count))
        {
            Changed?.Invoke(this, new MarkdownChangedEventArgs(cleared > 0 ? 0 : first));
        }
    }

    /// <summary>Takes the new lines of a fence open at the end; false when there is none, or a line closed it.</summary>
    private bool InFence()
    {
        if (_fence is not { } fence)
        {
            return false;
        }

        string pending = _text.ToString(fence.LineStart, _text.Length - fence.LineStart);
        Read += pending.Length;
        int start = 0;
        for (int end = pending.IndexOf('\n', start); end >= 0; end = pending.IndexOf('\n', start))
        {
            string line = pending[start..end].TrimEnd('\r');
            if (MarkdownLines.Closes(line, fence.Mark, fence.Length))
            {
                return false;
            }

            fence.Add(MarkdownLines.Unindent(line, fence.Indent));
            start = end + 1;
        }

        string partial = pending[start..];
        if (MarkdownLines.Closes(partial.TrimEnd('\r'), fence.Mark, fence.Length))
        {
            return false;
        }

        fence.LineStart += start;
        int index = _blocks.Count - 1;
        string code = fence.Code(partial.Length > 0 ? MarkdownLines.Unindent(partial.TrimEnd('\r'), fence.Indent) : null);
        _blocks[index] = _blocks[index] with { Code = code };
        Changed?.Invoke(this, new MarkdownChangedEventArgs(index));
        return true;
    }

    /// <summary>Follows the fence the reader left open at the end, once its opening line is whole.</summary>
    private void Stream(OpenFence? open)
    {
        if (open is null || _blocks.Count == 0 || _blocks[^1].Kind != MarkdownBlockKind.Code)
        {
            return;
        }

        bool ended = _text.Length > 0 && _text[^1] == '\n';
        if (!ended && open.Lines.Count == 0)
        {
            return;
        }

        int whole = ended ? open.Lines.Count : open.Lines.Count - 1;
        int lineStart = _text.Length;
        if (!ended)
        {
            while (lineStart > 0 && _text[lineStart - 1] != '\n')
            {
                lineStart--;
            }
        }

        _fence = new Streaming(open.Mark, open.Length, open.Indent, lineStart);
        foreach (string line in open.Lines.Take(whole))
        {
            _fence.Add(line);
        }
    }

    /// <summary>A fence followed line by line: its whole lines so far, and where its unfinished line starts.</summary>
    private sealed class Streaming(char mark, int length, int indent, int lineStart)
    {
        private readonly StringBuilder _code = new();
        private int _lines;

        public char Mark { get; } = mark;

        public int Length { get; } = length;

        public int Indent { get; } = indent;

        public int LineStart { get; set; } = lineStart;

        public void Add(string line)
        {
            if (_lines++ > 0)
            {
                _code.Append('\n');
            }

            _code.Append(line);
        }

        /// <summary>The code: the whole lines and the unfinished one, as the reader would join them.</summary>
        public string Code(string? partial) =>
            partial is null ? _code.ToString() : _lines > 0 ? string.Concat(_code.ToString(), "\n", partial) : partial;
    }
}
