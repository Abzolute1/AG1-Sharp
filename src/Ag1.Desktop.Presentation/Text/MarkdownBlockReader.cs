namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Reads a model's Markdown line by line into flat blocks (v11 stage B). It holds at most one open leaf, a paragraph, a table
/// or a fence, inside the open quotation and list items; a block is given out when it closes, in the order of the text. It
/// marks the last line where nothing was open (no list, no quotation, no leaf): reading again from there gives the same blocks
/// as reading from the start, which is what lets <see cref="MarkdownDocument"/> freeze every block before it. Lists are read
/// leniently, as models write them: a marker two columns right of an item's marker nests under it.
/// </summary>
internal sealed class MarkdownBlockReader
{
    private readonly List<int> _items = [];
    private int _quote;
    private Leaf? _leaf;
    private bool _whole = true;

    /// <summary>A reader of text whose first line, at <paramref name="start"/>, has nothing open before it.</summary>
    public MarkdownBlockReader(int start = 0)
    {
        Restart = start;
    }

    /// <summary>The blocks given out so far, each with the offset of its first line.</summary>
    public List<(MarkdownBlock Block, int Start)> Blocks { get; } = [];

    /// <summary>The offset of the last line read with nothing open before it; reading again from there gives the same blocks.</summary>
    public int Restart { get; private set; }

    /// <summary>Reads every line of <paramref name="text"/>, its offsets counted from <paramref name="offset"/>.</summary>
    public void Read(string text, int offset)
    {
        int start = 0;
        while (start <= text.Length)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0)
            {
                if (start < text.Length)
                {
                    // An unfinished line may yet turn out to be another block: it never marks a place to read again from.
                    _whole = false;
                    Line(text[start..], offset + start);
                }

                break;
            }

            _whole = true;
            Line(text[start..end], offset + start);
            start = end + 1;
        }
    }

    /// <summary>The fence still open at the end of the text, outside any quotation; null when there is none.</summary>
    public OpenFence? Fence { get; private set; }

    /// <summary>
    /// Closes what is open: an unclosed fence runs to the end of the text. A bare drawing whose first line is still unfinished
    /// is not given out as open: that line may yet close it.
    /// </summary>
    public void Finish()
    {
        if (_leaf is { Kind: MarkdownBlockKind.Code, Quote: 0 } fence && (fence.Mark != MarkdownLines.SvgMark || _whole || fence.Lines.Count > 1))
        {
            Fence = new OpenFence(fence.Mark, fence.FenceLength, fence.Indent, fence.Language, fence.Depth, [.. fence.Lines]);
        }

        Close();
        _items.Clear();
    }

    private void Line(string raw, int offset)
    {
        string line = raw.EndsWith('\r') ? raw[..^1] : raw;
        if (InFence(line))
        {
            return;
        }

        (int quote, string rest) = MarkdownLines.Quotes(line, int.MaxValue);
        bool blank = rest.AsSpan().IsWhiteSpace();
        int indent = MarkdownLines.Indent(rest, out int start);
        string content = rest[start..].TrimEnd();
        bool svg = indent <= 3 && MarkdownLines.IsBareSvg(content);
        if (quote != _quote)
        {
            if (quote < _quote && _leaf is { IsText: true } && !blank && !svg && !Interrupts(content))
            {
                _leaf.Lines.Add(content);
                return;
            }

            Close();
            _items.Clear();
            _quote = quote;
        }

        if (blank)
        {
            Close();
            return;
        }

        if (MarkdownLines.TryMarker(content, out bool ordered, out int number, out string text, out bool? box) && !MarkdownLines.IsRule(content)
            && (_items.Count > 0 || _leaf is not { Kind: MarkdownBlockKind.Paragraph } || (text.Length > 0 && (!ordered || number == 1))))
        {
            Item(indent, offset, ordered ? MarkdownBlockKind.Numbered : MarkdownBlockKind.Bullet, number, text, box);
            return;
        }

        if (!svg && GoesOn(content))
        {
            return;
        }

        Close();
        while (_items.Count > 0 && indent < _items[^1] + 2)
        {
            _items.RemoveAt(_items.Count - 1);
        }

        if (svg)
        {
            // A drawing a model wrote outside a fence reads as a fence of its own whose first and last lines are code.
            MarkClean(offset);
            _leaf = new Leaf(MarkdownBlockKind.Code, offset, _items.Count, _quote) { Mark = MarkdownLines.SvgMark, Language = "svg", Indent = indent };
            _leaf.Lines.Add(rest[start..]);
            if (MarkdownLines.IsWholeSvg(content))
            {
                Close();
            }

            return;
        }

        Begin(indent, content, offset);
    }

    /// <summary>A line of an open fence: its code, or its closing; false when no fence is open or its quotation ended before the line.</summary>
    private bool InFence(string line)
    {
        if (_leaf is not { Kind: MarkdownBlockKind.Code } fence)
        {
            return false;
        }

        (int inside, string code) = MarkdownLines.Quotes(line, fence.Quote);
        if (inside != fence.Quote)
        {
            Close();
            return false;
        }

        bool closes = MarkdownLines.Closes(code, fence.Mark, fence.FenceLength);
        if (!closes || fence.Mark == MarkdownLines.SvgMark)
        {
            fence.Lines.Add(MarkdownLines.Unindent(code, fence.Indent));
        }

        if (closes)
        {
            Close();
        }

        return true;
    }

    /// <summary>A line that goes on with the open paragraph or table, or makes the paragraph's last line a table's header.</summary>
    private bool GoesOn(string content)
    {
        if (_leaf is { IsText: true } paragraph)
        {
            if (paragraph.Kind == MarkdownBlockKind.Paragraph && paragraph.Depth == _items.Count && paragraph.Lines[^1].Contains('|', StringComparison.Ordinal)
                && MarkdownLines.TryDelimiterRow(content, out IReadOnlyList<MarkdownAlignment> alignments)
                && MarkdownLines.Cells(paragraph.Lines[^1]).Count == alignments.Count)
            {
                Table(paragraph, alignments);
                return true;
            }

            if (!Interrupts(content))
            {
                paragraph.Lines.Add(content);
                return true;
            }
        }

        if (_leaf is { Kind: MarkdownBlockKind.Table } table && content.Contains('|', StringComparison.Ordinal) && !Interrupts(content))
        {
            table.Lines.Add(content);
            return true;
        }

        return false;
    }

    /// <summary>A line that starts a block of its own rather than going on with a paragraph.</summary>
    private static bool Interrupts(string content) =>
        MarkdownLines.TryFence(content, out _, out _, out _)
        || MarkdownLines.TryHeading(content, out _, out _)
        || MarkdownLines.IsRule(content);

    private void Item(int indent, int offset, MarkdownBlockKind kind, int number, string text, bool? box)
    {
        Close();
        while (_items.Count > 0 && indent < _items[^1] + 2)
        {
            int marker = _items[^1];
            _items.RemoveAt(_items.Count - 1);
            if (indent + 1 >= marker)
            {
                break;
            }
        }

        MarkClean(offset);
        _leaf = new Leaf(kind, offset, _items.Count, _quote) { Number = number, Box = box };
        _leaf.Lines.Add(text);
        _items.Add(indent);
    }

    private void Begin(int indent, string content, int offset)
    {
        MarkClean(offset);
        if (MarkdownLines.TryFence(content, out char mark, out int length, out string language))
        {
            _leaf = new Leaf(MarkdownBlockKind.Code, offset, _items.Count, _quote) { Mark = mark, FenceLength = length, Language = language, Indent = indent };
            return;
        }

        if (MarkdownLines.TryHeading(content, out int level, out string heading))
        {
            Emit(new MarkdownBlock(MarkdownBlockKind.Heading, MarkdownInlines.Parse(heading), Level: level) { Depth = _items.Count, Quote = _quote }, offset);
            return;
        }

        if (MarkdownLines.IsRule(content))
        {
            Emit(new MarkdownBlock(MarkdownBlockKind.Rule, []) { Depth = _items.Count, Quote = _quote }, offset);
            return;
        }

        _leaf = new Leaf(MarkdownBlockKind.Paragraph, offset, _items.Count, _quote);
        _leaf.Lines.Add(content);
    }

    /// <summary>A line read with no list, no quotation and no leaf open: reading again from here gives the same blocks.</summary>
    private void MarkClean(int offset)
    {
        if (_whole && _items.Count == 0 && _quote == 0 && _leaf is null)
        {
            Restart = offset;
        }
    }

    /// <summary>The paragraph's last line is the header of a table whose delimiter row this line is.</summary>
    private void Table(Leaf paragraph, IReadOnlyList<MarkdownAlignment> alignments)
    {
        string header = paragraph.Lines[^1];
        paragraph.Lines.RemoveAt(paragraph.Lines.Count - 1);
        int start = paragraph.Start;
        if (paragraph.Lines.Count > 0)
        {
            Close();
        }

        _leaf = new Leaf(MarkdownBlockKind.Table, start, paragraph.Depth, paragraph.Quote) { Alignments = alignments };
        _leaf.Lines.Add(header);
    }

    private void Close()
    {
        if (_leaf is not { } leaf)
        {
            return;
        }

        _leaf = null;
        MarkdownBlock block = leaf.Kind switch
        {
            MarkdownBlockKind.Code => new MarkdownBlock(MarkdownBlockKind.Code, [], Code: string.Join('\n', leaf.Lines), Language: leaf.Language) { Depth = leaf.Depth, Quote = leaf.Quote },
            MarkdownBlockKind.Table => new MarkdownBlock(MarkdownBlockKind.Table, []) { Depth = leaf.Depth, Quote = leaf.Quote, Table = TableOf(leaf) },
            _ => new MarkdownBlock(leaf.Kind, MarkdownInlines.Parse(string.Join('\n', leaf.Lines.Select(static line => line.Trim()))), Number: leaf.Number) { Depth = leaf.Depth, Quote = leaf.Quote, Checked = leaf.Box },
        };
        if (block.Kind != MarkdownBlockKind.Paragraph || !block.Runs.Any(static run => run.Image))
        {
            Emit(block, leaf.Start);
            return;
        }

        // A paragraph's pictures stand where they are written, each a block of its own between the words before and after it.
        var words = new List<MarkdownRun>();
        foreach (MarkdownRun run in block.Runs)
        {
            if (!run.Image)
            {
                words.Add(run);
                continue;
            }

            EmitWords(block, words, leaf.Start);
            Emit(block with { Kind = MarkdownBlockKind.Image, Runs = [run] }, leaf.Start);
        }

        EmitWords(block, words, leaf.Start);
    }

    /// <summary>The words of a paragraph gathered before a picture, as a paragraph of their own when they are more than white space.</summary>
    private void EmitWords(MarkdownBlock paragraph, List<MarkdownRun> words, int start)
    {
        if (words.Any(static run => run.Code || !string.IsNullOrWhiteSpace(run.Text)))
        {
            List<MarkdownRun> trimmed = [.. words];
            trimmed[0] = trimmed[0].Code ? trimmed[0] : trimmed[0] with { Text = trimmed[0].Text.TrimStart() };
            trimmed[^1] = trimmed[^1].Code ? trimmed[^1] : trimmed[^1] with { Text = trimmed[^1].Text.TrimEnd() };
            Emit(paragraph with { Runs = [.. trimmed.Where(static run => run.Text.Length > 0)] }, start);
        }

        words.Clear();
    }

    private static MarkdownTable TableOf(Leaf leaf)
    {
        int columns = leaf.Alignments.Count;
        IReadOnlyList<MarkdownRun>[] Row(string line)
        {
            IReadOnlyList<string> cells = MarkdownLines.Cells(line);
            return [.. Enumerable.Range(0, columns).Select(column => column < cells.Count ? MarkdownInlines.Parse(cells[column]) : [])];
        }

        return new MarkdownTable(leaf.Alignments, Row(leaf.Lines[0]), [.. leaf.Lines.Skip(1).Select(Row)]);
    }

    private void Emit(MarkdownBlock block, int start) => Blocks.Add((block, start));

    /// <summary>The block being read: its lines so far and what its first line said.</summary>
    private sealed class Leaf(MarkdownBlockKind kind, int start, int depth, int quote)
    {
        public MarkdownBlockKind Kind { get; } = kind;

        /// <summary>Whether it is text that a following line can go on with: a paragraph or an item's first paragraph.</summary>
        public bool IsText => Kind is MarkdownBlockKind.Paragraph or MarkdownBlockKind.Bullet or MarkdownBlockKind.Numbered;

        public int Start { get; } = start;

        public int Depth { get; } = depth;

        public int Quote { get; } = quote;

        public List<string> Lines { get; } = [];

        public int Number { get; init; }

        public bool? Box { get; init; }

        public char Mark { get; init; }

        public int FenceLength { get; init; }

        public string Language { get; init; } = string.Empty;

        public int Indent { get; init; }

        public IReadOnlyList<MarkdownAlignment> Alignments { get; init; } = [];
    }
}
