using System.Text;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>Writes a tree as Markdown, its white space collapsed outside code blocks.</summary>
internal sealed class MarkdownWriter(Uri page)
{
    private StringBuilder _text = new();
    private readonly Stack<int?> _lists = new();
    private readonly Stack<int> _rows = new();
    private bool _pre;

    public void Write(PageReader.Node node)
    {
        if (string.Equals(node.Name, "#text", StringComparison.Ordinal))
        {
            Inline(node.Text);
            return;
        }

        if (PageReader.IsDropped(node) || WriteShaped(node))
        {
            return;
        }

        bool block = PageReader.Blocks.Contains(node.Name);
        if (block)
        {
            Break(2);
        }

        Children(node);
        if (block)
        {
            Break(2);
        }
    }

    /// <summary>Writes an element whose Markdown has a shape of its own; false for any other.</summary>
    private bool WriteShaped(PageReader.Node node)
    {
        switch (node.Name)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                Around(node, new string('#', node.Name[1] - '0') + " ", string.Empty, lines: 2);
                return true;
            case "br":
                Break(1);
                return true;
            case "hr":
                Break(2);
                _text.Append("---");
                Break(2);
                return true;
            case "pre":
                Code(node);
                return true;
            case "code" when !_pre:
                _text.Append('`');
                Children(node);
                _text.Append('`');
                return true;
            case "ul" or "ol":
                // An ordered list counts its items, from its start when it names one.
                _lists.Push(string.Equals(node.Name, "ol", StringComparison.Ordinal) ? (int.TryParse(node.Attribute("start"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int start) && start is > 0 and < 1_000_000 ? start - 1 : 0) : null);
                Around(node, string.Empty, string.Empty, lines: 1);
                _lists.Pop();
                return true;
            case "li":
                Around(node, Bullet(), string.Empty, lines: 1);
                return true;
            case "table":
                _rows.Push(0);
                Around(node, string.Empty, string.Empty, lines: 2);
                _rows.Pop();
                return true;
            case "tr":
                Row(node);
                return true;
            case "td" or "th":
                Cell(node);
                return true;
            case "a" when Link(node.Attribute("href")) is { } target:
                Anchor(node, target);
                return true;
            case "img" when node.Attribute("alt") is { Length: > 0 } alt:
                Inline("[image: " + alt + "]");
                return true;
            default:
                return false;
        }
    }

    /// <summary>The element's children on lines of their own, after <paramref name="before"/>.</summary>
    private void Around(PageReader.Node node, string before, string after, int lines)
    {
        Break(lines);
        _text.Append(before);
        Children(node);
        _text.Append(after);
        Break(lines);
    }

    /// <summary>A table's row on one line; after a first row of header cells, the line that makes it the table's header.</summary>
    private void Row(PageReader.Node node)
    {
        Around(node, "| ", string.Empty, lines: 1);
        int index = _rows.Count > 0 ? _rows.Pop() : 0;
        _rows.Push(index + 1);
        PageReader.Node[] cells = [.. node.Children.Where(static child => child.Name is "td" or "th" && !PageReader.IsDropped(child))];
        if (index == 0 && cells.Length > 0 && cells.All(static cell => cell.Name is "th"))
        {
            _text.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", cells.Length)));
            Break(1);
        }
    }

    /// <summary>A table's cell on one line: what it holds with its line breaks as spaces and its bars escaped, then the bar after it.</summary>
    private void Cell(PageReader.Node node)
    {
        // The cell is written apart, so that its blocks' line breaks never reach the row.
        StringBuilder row = _text;
        _text = new StringBuilder();
        Children(node);
        string held = _text.ToString();
        _text = row;
        string cell = string.Join(' ', held.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)).Replace("|", "\\|", StringComparison.Ordinal);
        _text.Append(cell).Append(cell.Length > 0 ? " | " : "| ");
    }

    /// <summary>The marker of a list item: indented two spaces a level, a number in an ordered list, else a dash.</summary>
    private string Bullet()
    {
        string indent = new(' ', Math.Max(0, _lists.Count - 1) * 2);
        if (_lists.Count == 0 || _lists.Peek() is not { } number)
        {
            return indent + "- ";
        }

        _lists.Pop();
        _lists.Push(number + 1);
        return indent + (number + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ". ";
    }

    /// <summary>The language a code block names in its class or its code's, such as <c>language-python</c>; empty with none.</summary>
    private static string LanguageOf(PageReader.Node pre)
    {
        foreach (string? classes in pre.Children.Where(static child => string.Equals(child.Name, "code", StringComparison.Ordinal)).Select(static child => child.Attribute("class")).Prepend(pre.Attribute("class")))
        {
            foreach (string name in (classes ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string language = name.StartsWith("language-", StringComparison.Ordinal) ? name[9..] : name.StartsWith("lang-", StringComparison.Ordinal) ? name[5..] : string.Empty;
                if (language.Length is > 0 and <= 32 && language.All(static one => char.IsAsciiLetterOrDigit(one) || one is '+' or '#' or '-' or '_'))
                {
                    return language.ToLowerInvariant();
                }
            }
        }

        return string.Empty;
    }

    private void Code(PageReader.Node node)
    {
        Break(2);
        _text.Append("```").Append(LanguageOf(node)).Append('\n');
        _pre = true;
        Children(node);
        _pre = false;
        if (_text.Length > 0 && _text[^1] != '\n')
        {
            _text.Append('\n');
        }

        _text.Append("```");
        Break(2);
    }

    private void Anchor(PageReader.Node node, string target)
    {
        int before = _text.Length;
        Children(node);
        string label = _text.ToString(before, _text.Length - before).Trim();
        _text.Length = before;
        if (label.Length > 0)
        {
            Space();
            _text.Append('[').Append(label).Append("](").Append(target).Append(')');
        }
    }

    public string Result()
    {
        string[] lines = _text.ToString().Split('\n');
        var result = new StringBuilder();
        int blank = 0;
        foreach (string raw in lines)
        {
            string line = raw.TrimEnd();
            if (line.Length == 0)
            {
                blank++;
                continue;
            }

            if (result.Length > 0)
            {
                result.Append(blank > 0 ? "\n\n" : "\n");
            }

            result.Append(line);
            blank = 0;
        }

        return result.ToString();
    }

    private void Children(PageReader.Node node)
    {
        foreach (PageReader.Node child in node.Children)
        {
            Write(child);
        }
    }

    private void Inline(string text)
    {
        if (_pre)
        {
            _text.Append(text.Replace("\r\n", "\n", StringComparison.Ordinal));
            return;
        }

        bool spaceBefore = text.Length > 0 && char.IsWhiteSpace(text[0]);
        string[] words = text.Split((char[])[' ', '\t', '\n', '\r', '\f', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            if (spaceBefore)
            {
                Space();
            }

            return;
        }

        if (spaceBefore)
        {
            Space();
        }

        _text.AppendJoin(' ', words);
        if (char.IsWhiteSpace(text[^1]))
        {
            _text.Append(' ');
        }
    }

    private void Space()
    {
        if (_text.Length > 0 && !char.IsWhiteSpace(_text[^1]) && _text[^1] is not ('[' or '(' or '`'))
        {
            _text.Append(' ');
        }
    }

    private void Break(int lines)
    {
        int have = 0;
        for (int index = _text.Length - 1; index >= 0 && _text[index] is '\n' or ' '; index--)
        {
            if (_text[index] == '\n')
            {
                have++;
            }
        }

        while (_text.Length > 0 && _text[^1] == ' ')
        {
            _text.Length--;
        }

        if (_text.Length > 0)
        {
            _text.Append('\n', Math.Max(0, lines - have));
        }
    }

    private string? Link(string? href)
    {
        if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(page, href.Trim(), out Uri? target))
        {
            return null;
        }

        return target.Scheme is "http" or "https" ? target.GetComponents(UriComponents.AbsoluteUri, UriFormat.UriEscaped) : null;
    }
}
