using System.Text;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Gathers one <c>text</c> element's characters into runs and lines as SVG lays them out: white space collapsed across the whole
/// element (each line break and tab a space, a space after a space dropped, none at its start or end) unless
/// <c>xml:space="preserve"</c> keeps it; a position given by an element moving the next character drawn, a new <c>x</c> or <c>y</c>
/// starting a new line (SVG's text chunk), <c>dx</c> and <c>dy</c> moving it from where it would be.
/// </summary>
internal sealed class SvgTextBuilder
{
    private readonly List<SvgTextChunk> _chunks = [];
    private List<SvgTextRun>? _runs;
    private double? _x;
    private double? _y;
    private double _dx;
    private double _dy;
    private bool _afterSpace = true;
    private bool _trailingSpace;

    /// <summary>Whether a run is painted with something that is not a colour, such as a pattern: the text cannot be drawn.</summary>
    public bool Unknown { get; private set; }

    /// <summary>How many characters it holds so far.</summary>
    public int Characters { get; private set; }

    /// <summary>How many runs it holds so far.</summary>
    public int Runs { get; private set; }

    /// <summary>Takes the position <paramref name="element"/> gives the next character drawn: its <c>x</c>, <c>y</c>, <c>dx</c> and <c>dy</c>.</summary>
    public void Move(XElement element, SvgTextStyle style)
    {
        if (First(element, "x", style.FontSize, style.Width) is { } x)
        {
            _x = x;
        }

        if (First(element, "y", style.FontSize, style.Height) is { } y)
        {
            _y = y;
        }

        _dx += First(element, "dx", style.FontSize, style.Width) ?? 0;
        _dy += First(element, "dy", style.FontSize, style.Height) ?? 0;
    }

    /// <summary>Adds the characters of <paramref name="raw"/>, drawn in <paramref name="style"/> on <paramref name="baseline"/>.</summary>
    public void Add(string raw, SvgTextStyle style, SvgTextBaseline baseline)
    {
        string text = Collapse(raw, style.Preserve);
        if (text.Length == 0)
        {
            return;
        }

        Unknown |= style.Fill.Kind is SvgPaintKind.Unknown || (style.Fill.Kind is SvgPaintKind.None && style.Stroke.Kind is SvgPaintKind.Unknown);
        var run = new SvgTextRun(text, _dx, _dy, style.FontSize, style.Weight, style.Italic, style.Font, style.Ink(), baseline);
        if (_runs is null || _x is not null || _y is not null)
        {
            bool first = _runs is null;
            _runs = [];
            _chunks.Add(new SvgTextChunk(_x ?? (first ? 0 : null), _y ?? (first ? 0 : null), style.Anchor, _runs));
        }

        // Characters that go on in the same style, such as text split by an entity or a CDATA section, are one run.
        if (_runs is [.., var last] && run.Dx == 0 && run.Dy == 0 && last with { Text = string.Empty, Dx = 0, Dy = 0 } == run with { Text = string.Empty })
        {
            _runs[^1] = last with { Text = last.Text + text };
        }
        else
        {
            _runs.Add(run);
            Runs++;
        }

        (_x, _y, _dx, _dy) = (null, null, 0, 0);
        Characters += text.Length;
    }

    /// <summary>The lines gathered, the space at the end of the last taken off.</summary>
    public IReadOnlyList<SvgTextChunk> Finish()
    {
        if (_trailingSpace && _runs is { Count: > 0 } runs)
        {
            SvgTextRun last = runs[^1];
            runs[^1] = last with { Text = last.Text[..^1] };
            if (runs[^1].Text.Length == 0)
            {
                runs.RemoveAt(runs.Count - 1);
                Runs--;
            }

            if (runs.Count == 0)
            {
                _chunks.RemoveAt(_chunks.Count - 1);
            }
        }

        return _chunks;
    }

    /// <summary>The first length of an attribute that may list one per character; the others are refused before this is read.</summary>
    private static double? First(XElement element, string name, double fontSize, double percentOf) =>
        SvgLength.List((string?)element.Attribute(name), fontSize, percentOf) is [var first, ..] ? first : null;

    private string Collapse(string raw, bool preserve)
    {
        var text = new StringBuilder(raw.Length);
        foreach (char read in raw)
        {
            char c = read is '\n' or '\r' or '\t' ? ' ' : read;
            if (char.IsControl(c))
            {
                continue;
            }

            if (c == ' ' && !preserve)
            {
                if (_afterSpace)
                {
                    continue;
                }

                _afterSpace = true;
                _trailingSpace = true;
            }
            else
            {
                _afterSpace = c == ' ';
                _trailingSpace = false;
            }

            text.Append(c);
        }

        return text.ToString();
    }
}
