using System.Text;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Reads one block's inline text in a single pass, after CommonMark's algorithm and GitHub's extensions (v11 stage B): code
/// spans, strong and emphasis by delimiter runs with the rule of three, <c>~~strike~~</c>, links and images by brackets,
/// <c>&lt;autolinks&gt;</c> and bare <c>https://</c> and <c>www.</c> addresses, and backslash escapes. Its cost is linear in
/// the text: a code span finds its closing run from a table built once, a link's address and an autolink are read at most
/// <see cref="MaxAddress"/> characters ahead, and emphasis keeps CommonMark's lower bounds so that no opener is looked at twice.
/// Anything without its partner stays text, as written.
/// </summary>
internal sealed class InlineParser
{
    /// <summary>The longest address a link or an autolink may have.</summary>
    public const int MaxAddress = 2048;

    private readonly string _text;
    private readonly InlineNode _root = new(InlineKind.Root);
    private readonly StringBuilder _plain = new();
    private readonly List<(int Start, int Length)> _ticks = [];
    private readonly List<int> _nextSameTicks = [];
    private int _tickIndex;
    private InlineNode? _lastDelimiter;
    private InlineNode? _lastBracket;
    private int _bracketOrder;
    private int _inactiveBelow;

    private InlineParser(string text)
    {
        _text = text;
        IndexTicks();
    }

    /// <summary>The styled runs of <paramref name="text"/>.</summary>
    public static IReadOnlyList<MarkdownRun> Parse(string text)
    {
        var parser = new InlineParser(text);
        parser.Scan();
        parser.ProcessEmphasis(bottom: null);
        return InlineRuns.Of(parser._root);
    }

    private void Scan()
    {
        int index = 0;
        while (index < _text.Length)
        {
            char c = _text[index];
            index = c switch
            {
                '\\' => Escape(index),
                '`' => CodeSpan(index),
                '*' or '_' or '~' => DelimiterRun(index),
                '[' => OpenBracket(index, image: false),
                '!' when index + 1 < _text.Length && _text[index + 1] == '[' => OpenBracket(index, image: true),
                ']' => CloseBracket(index),
                '<' => AngleLink(index),
                'h' or 'H' or 'w' or 'W' => BareLink(index),
                _ => Literal(index, 1),
            };
        }

        Flush();
    }

    private int Literal(int index, int length)
    {
        _plain.Append(_text, index, length);
        return index + length;
    }

    private int Escape(int index)
    {
        char next = index + 1 < _text.Length ? _text[index + 1] : '\0';
        if (next == '\n' || (next is > ' ' and < (char)128 && IsPunctuation(next)))
        {
            // An escaped mark is text; a backslash at a line's end is the line break it already is.
            _plain.Append(next);
            return index + 2;
        }

        return Literal(index, 1);
    }

    /// <summary>Every run of backticks, and for each the next run of the same length: a code span's closing run is found in constant time.</summary>
    private void IndexTicks()
    {
        int index = 0;
        while (index < _text.Length)
        {
            if (_text[index] != '`')
            {
                index++;
                continue;
            }

            int start = index;
            while (index < _text.Length && _text[index] == '`')
            {
                index++;
            }

            _ticks.Add((start, index - start));
        }

        var nextOfLength = new Dictionary<int, int>();
        _nextSameTicks.AddRange(Enumerable.Repeat(-1, _ticks.Count));
        for (int run = _ticks.Count - 1; run >= 0; run--)
        {
            _nextSameTicks[run] = nextOfLength.TryGetValue(_ticks[run].Length, out int next) ? next : -1;
            nextOfLength[_ticks[run].Length] = run;
        }
    }

    private int CodeSpan(int index)
    {
        while (_tickIndex < _ticks.Count && _ticks[_tickIndex].Start < index)
        {
            _tickIndex++;
        }

        if (_tickIndex >= _ticks.Count || _ticks[_tickIndex].Start != index)
        {
            // Inside a run whose first backtick was escaped: the rest is text.
            int end = index;
            while (end < _text.Length && _text[end] == '`')
            {
                end++;
            }

            return Literal(index, end - index);
        }

        (int start, int length) = _ticks[_tickIndex];
        int closing = _nextSameTicks[_tickIndex];
        if (closing < 0)
        {
            return Literal(start, length);
        }

        int from = start + length;
        string code = _text[from.._ticks[closing].Start].Replace('\n', ' ');
        if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.AsSpan().Trim(' ').Length > 0)
        {
            code = code[1..^1];
        }

        Flush();
        _root.Append(new InlineNode(InlineKind.Code, code));
        return _ticks[closing].Start + length;
    }

    private int DelimiterRun(int index)
    {
        char c = _text[index];
        int end = index;
        while (end < _text.Length && _text[end] == c)
        {
            end++;
        }

        int length = end - index;
        char before = index > 0 ? _text[index - 1] : '\n';
        char after = end < _text.Length ? _text[end] : '\n';
        bool left = !char.IsWhiteSpace(after) && (!IsPunctuation(after) || char.IsWhiteSpace(before) || IsPunctuation(before));
        bool right = !char.IsWhiteSpace(before) && (!IsPunctuation(before) || char.IsWhiteSpace(after) || IsPunctuation(after));
        bool canOpen = c == '_' ? left && (!right || IsPunctuation(before)) : left;
        bool canClose = c == '_' ? right && (!left || IsPunctuation(after)) : right;
        if ((!canOpen && !canClose) || (c == '~' && length > 2))
        {
            return Literal(index, length);
        }

        Flush();
        var node = new InlineNode(InlineKind.Text, new string(c, length))
        {
            Delimiter = c,
            Count = length,
            Original = length,
            CanOpen = canOpen,
            CanClose = canClose,
            PreviousDelimiter = _lastDelimiter,
        };
        _lastDelimiter?.NextDelimiter = node;
        _lastDelimiter = node;
        _root.Append(node);
        return end;
    }

    private int OpenBracket(int index, bool image)
    {
        Flush();
        var node = new InlineNode(InlineKind.Text, image ? "![" : "[")
        {
            IsBracket = true,
            IsImage = image,
            PreviousBracket = _lastBracket,
            DelimiterBottom = _lastDelimiter,
            Order = ++_bracketOrder,
        };
        _lastBracket = node;
        _root.Append(node);
        return index + (image ? 2 : 1);
    }

    private int CloseBracket(int index)
    {
        InlineNode? opener = _lastBracket;
        if (opener is null)
        {
            return Literal(index, 1);
        }

        _lastBracket = opener.PreviousBracket;
        opener.IsBracket = false;
        if ((!opener.IsImage && opener.Order <= _inactiveBelow) || !InlineAddress.TryLinkTail(_text, index + 1, out string target, out int end))
        {
            return Literal(index, 1);
        }

        Flush();
        var link = new InlineNode(opener.IsImage ? InlineKind.Image : InlineKind.Link) { Target = target };
        opener.MoveFollowingInto(link, end: null);
        ProcessEmphasis(opener.DelimiterBottom);
        opener.InsertAfter(link);
        opener.Detach();
        if (!opener.IsImage)
        {
            // Links do not hold links: every bracket opened before this one is text now.
            _inactiveBelow = opener.Order;
        }

        return end;
    }

    private int AngleLink(int index)
    {
        if (InlineAddress.TryAngle(_text, index, out string address, out string target, out int end))
        {
            Flush();
            var link = new InlineNode(InlineKind.Link) { Target = target };
            link.Append(new InlineNode(InlineKind.Text, address));
            _root.Append(link);
            return end;
        }

        return Literal(index, 1);
    }

    private int BareLink(int index)
    {
        if (InlineAddress.TryBare(_text, index, out string target, out int end))
        {
            Flush();
            var link = new InlineNode(InlineKind.Link) { Target = target };
            link.Append(new InlineNode(InlineKind.Text, _text[index..end]));
            _root.Append(link);
            return end;
        }

        return Literal(index, 1);
    }

    private void Flush()
    {
        if (_plain.Length > 0)
        {
            _root.Append(new InlineNode(InlineKind.Text, _plain.ToString()));
            _plain.Clear();
        }
    }

    /// <summary>CommonMark's "process emphasis" over the delimiters above <paramref name="bottom"/>, which it then removes.</summary>
    private void ProcessEmphasis(InlineNode? bottom)
    {
        var openersBottom = new InlineNode?[18];
        Array.Fill(openersBottom, bottom);
        InlineNode? closer = _lastDelimiter;
        while (closer is not null && !ReferenceEquals(closer.PreviousDelimiter, bottom) && !ReferenceEquals(closer, bottom))
        {
            closer = closer.PreviousDelimiter;
        }

        if (ReferenceEquals(closer, bottom))
        {
            closer = null;
        }

        while (closer is not null)
        {
            if (!closer.CanClose)
            {
                closer = closer.NextDelimiter;
                continue;
            }

            int slot = (Slot(closer.Delimiter) * 6) + (closer.CanOpen ? 3 : 0) + (closer.Original % 3);
            InlineNode? opener = closer.PreviousDelimiter;
            while (opener is not null && !ReferenceEquals(opener, bottom) && !ReferenceEquals(opener, openersBottom[slot]) && !Matches(opener, closer))
            {
                opener = opener.PreviousDelimiter;
            }

            if (opener is not null && !ReferenceEquals(opener, bottom) && !ReferenceEquals(opener, openersBottom[slot]))
            {
                closer = Wrap(opener, closer);
                continue;
            }

            openersBottom[slot] = closer.PreviousDelimiter;
            InlineNode? next = closer.NextDelimiter;
            if (!closer.CanOpen)
            {
                RemoveDelimiter(closer);
            }

            closer = next;
        }

        while (_lastDelimiter is not null && !ReferenceEquals(_lastDelimiter, bottom))
        {
            RemoveDelimiter(_lastDelimiter);
        }
    }

    /// <summary>Wraps what is between <paramref name="opener"/> and <paramref name="closer"/>; returns the closer to go on from.</summary>
    private InlineNode? Wrap(InlineNode opener, InlineNode closer)
    {
        int used = closer.Delimiter == '~' ? closer.Count : closer.Count >= 2 && opener.Count >= 2 ? 2 : 1;
        InlineKind kind = closer.Delimiter == '~' ? InlineKind.Strike : used == 2 ? InlineKind.Strong : InlineKind.Emphasis;
        opener.Count -= used;
        closer.Count -= used;
        opener.Text = new string(opener.Delimiter, opener.Count);
        closer.Text = new string(closer.Delimiter, closer.Count);

        var wrap = new InlineNode(kind);
        opener.MoveFollowingInto(wrap, closer);
        opener.InsertAfter(wrap);
        for (InlineNode? between = closer.PreviousDelimiter; between is not null && !ReferenceEquals(between, opener);)
        {
            InlineNode? before = between.PreviousDelimiter;
            RemoveDelimiter(between);
            between = before;
        }

        if (opener.Count == 0)
        {
            RemoveDelimiter(opener);
            opener.Detach();
        }

        if (closer.Count > 0)
        {
            return closer;
        }

        InlineNode? next = closer.NextDelimiter;
        RemoveDelimiter(closer);
        closer.Detach();
        return next;
    }

    private static bool Matches(InlineNode opener, InlineNode closer)
    {
        if (opener.Delimiter != closer.Delimiter || !opener.CanOpen)
        {
            return false;
        }

        if (closer.Delimiter == '~')
        {
            return opener.Count == closer.Count;
        }

        // The rule of three: a run that can both open and close matches only when the sum of the lengths is not a multiple of three.
        bool both = opener.CanClose || closer.CanOpen;
        return !both || (opener.Original + closer.Original) % 3 != 0 || (opener.Original % 3 == 0 && closer.Original % 3 == 0);
    }

    private void RemoveDelimiter(InlineNode node)
    {
        if (node.PreviousDelimiter is not null)
        {
            node.PreviousDelimiter.NextDelimiter = node.NextDelimiter;
        }

        if (node.NextDelimiter is not null)
        {
            node.NextDelimiter.PreviousDelimiter = node.PreviousDelimiter;
        }

        if (ReferenceEquals(_lastDelimiter, node))
        {
            _lastDelimiter = node.PreviousDelimiter;
        }

        node.PreviousDelimiter = null;
        node.NextDelimiter = null;
        node.Delimiter = '\0';
    }

    private static int Slot(char delimiter) => delimiter switch
    {
        '*' => 0,
        '_' => 1,
        _ => 2,
    };

    private static bool IsPunctuation(char c) => char.IsPunctuation(c) || char.IsSymbol(c);
}
