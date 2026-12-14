using System.Globalization;
using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The text between a model's code blocks and tables as one selectable passage (C15, C16; v11 stage B): paragraphs, headings on
/// a real size ramp, and list items with their markers hanging in a fixed column, so that a selection runs across them. A
/// quotation is a passage of its own behind a thin rule. As text streams, the open paragraph's last run grows in place, and
/// only what changed is made again; inline code has the code surface behind it.
/// </summary>
internal sealed class PassageSegment
{
    /// <summary>A list's hanging indent: its markers' column.</summary>
    private const double Hanging = 24;

    private readonly List<Item> _items = [];
    private readonly TextHighlighter _code = new();
    private readonly bool _quoted;
    private int _links;

    public PassageSegment(bool quoted)
    {
        _quoted = quoted;
        _code.Background = InlineText.CodeSurface;

        // A highlighter paints its own text colour, which is not the reading colour unless it is given it (the polish list's
        // "inline code too dim" of 2026-12-03): inline code reads in the foreground, on the card's surface.
        _code.Foreground = Ui.Brush("Ag1ForegroundBrush");
        Text = ReadingType.Body(new RichTextBlock
        {
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Ui.Brush(quoted ? "Ag1MutedForegroundBrush" : "Ag1ForegroundBrush"),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            SelectionHighlightColor = (SolidColorBrush)Ui.Brush("Ag1SelectionBrush"),
        });
        Text.TextHighlighters.Add(_code);
        Element = quoted
            ? new Border { BorderBrush = Ui.Brush("Ag1StrongBorderBrush"), BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Child = Text }
            : Text;
    }

    public FrameworkElement Element { get; }

    public RichTextBlock Text { get; }

    public int Count => _items.Count;

    /// <summary>Whether a block is text a passage holds.</summary>
    public static bool Takes(MarkdownBlock block) => block.Kind is MarkdownBlockKind.Paragraph or MarkdownBlockKind.Heading or MarkdownBlockKind.Bullet or MarkdownBlockKind.Numbered;

    public bool Accepts(MarkdownBlock block) => Takes(block) && (block.Quote > 0) == _quoted;

    public void Add(MarkdownBlock block, string links)
    {
        var paragraph = new Paragraph();
        Shape(paragraph, block, _items.Count == 0 ? null : _items[^1].Block);
        var item = new Item(block, paragraph);
        if (block.Kind is MarkdownBlockKind.Bullet or MarkdownBlockKind.Numbered)
        {
            paragraph.Inlines.Add(Marker(block));
        }

        foreach (MarkdownRun run in block.Runs)
        {
            IReadOnlyList<Inline> inlines = InlineText.Of(run, Text, Link(links));
            Append(paragraph, inlines);
            item.Runs.Add((run, inlines));
        }

        _items.Add(item);
        Text.Blocks.Add(paragraph);
        Mark(item);
    }

    /// <summary>Changes the block at <paramref name="index"/> in place, its runs that are the same kept; false when its shape changed.</summary>
    public bool TryUpdate(int index, MarkdownBlock block, string links)
    {
        Item item = _items[index];
        if (item.Block.Kind != block.Kind || item.Block.Level != block.Level || item.Block.Depth != block.Depth || item.Block.Quote != block.Quote
            || item.Block.Number != block.Number || item.Block.Checked != block.Checked)
        {
            return false;
        }

        List<(MarkdownRun Run, IReadOnlyList<Inline> Inlines)> runs = item.Runs;
        int same = 0;
        while (same < runs.Count && same < block.Runs.Count && runs[same].Run.Equals(block.Runs[same]))
        {
            same++;
        }

        if (same == runs.Count - 1 && same < block.Runs.Count && runs[same].Run is { Code: false, Target: null } last && last.SameStyle(block.Runs[same])
            && block.Runs[same].Text.StartsWith(last.Text, StringComparison.Ordinal) && InlineText.TryExtend(runs[same].Inlines, block.Runs[same].Text[last.Text.Length..]))
        {
            // The common case while a reply streams: the paragraph's last run grows.
            runs[same] = (block.Runs[same], runs[same].Inlines);
            same++;
        }

        for (int run = runs.Count - 1; run >= same; run--)
        {
            foreach (Inline inline in runs[run].Inlines)
            {
                item.Paragraph.Inlines.Remove(inline);
            }

            runs.RemoveAt(run);
        }

        for (int run = same; run < block.Runs.Count; run++)
        {
            IReadOnlyList<Inline> inlines = InlineText.Of(block.Runs[run], Text, Link(links));
            Append(item.Paragraph, inlines);
            runs.Add((block.Runs[run], inlines));
        }

        _items[index] = item with { Block = block };
        Mark(_items[index]);
        return true;
    }

    /// <summary>Keeps the first <paramref name="count"/> blocks.</summary>
    public void Trim(int count)
    {
        for (int index = _items.Count - 1; index >= count; index--)
        {
            Unmark(_items[index]);
            Text.Blocks.Remove(_items[index].Paragraph);
            _items.RemoveAt(index);
        }
    }

    /// <summary>Names the passage for UI Automation: its id, and its text without Markdown's marks.</summary>
    public void Name(string id)
    {
        AutomationProperties.SetAutomationId(Text, id);
        AutomationProperties.SetName(Text, string.Join('\n', _items.Select(static item => item.Block.PlainText)));
    }

    private string Link(string links) => string.Create(CultureInfo.InvariantCulture, $"{links}.link.{++_links}");

    private static void Append(Paragraph paragraph, IReadOnlyList<Inline> inlines)
    {
        foreach (Inline inline in inlines)
        {
            paragraph.Inlines.Add(inline);
        }
    }

    /// <summary>A block's paragraph: its size, its weight, and the space above it, by what it is and what is before it.</summary>
    private static void Shape(Paragraph paragraph, MarkdownBlock block, MarkdownBlock? before)
    {
        bool item = block.Kind is MarkdownBlockKind.Bullet or MarkdownBlockKind.Numbered;
        bool afterItem = before?.Kind is MarkdownBlockKind.Bullet or MarkdownBlockKind.Numbered;
        double left = ((item ? block.Depth + 1 : block.Depth) * Hanging) + (Math.Max(0, block.Quote - 1) * 12);
        double top = before is null ? 0 : block.Kind == MarkdownBlockKind.Heading ? 20 : item && afterItem ? 4 : afterItem && block.Depth > 0 ? 4 : 12;
        paragraph.Margin = new Thickness(left, top, 0, 0);
        if (item)
        {
            paragraph.TextIndent = -Hanging;
        }

        if (block.Kind == MarkdownBlockKind.Heading)
        {
            // 24, 17, 15 and 13 px at the design's 15 px reading text, stepping with the text size the owner chose.
            ReadingType.HeadingOf(paragraph, block.Level);
            paragraph.FontWeight = FontWeights.SemiBold;
            if (block.Level > 3)
            {
                paragraph.Foreground = Ui.Brush("Ag1SoftForegroundBrush");
            }
        }
    }

    /// <summary>A list item's marker in a column of its own, so that the item's wrapped lines line up under its text.</summary>
    private static InlineUIContainer Marker(MarkdownBlock block)
    {
        // The column sits on the line's baseline: it is as tall as the marker's text is above its own baseline, so the marker's
        // baseline is the line's and the line is no taller than the others. A box rests a little below, as a glyph does; a bullet
        // is drawn, a dot for a list and a dash for a list in it, centred on the text's lower case.
        FrameworkElement mark = block switch
        {
            { Checked: { } done } => Ui.Glyph(done ? (char)0xE73A : (char)0xE739, 14, "Ag1MutedForegroundBrush"),
            { Kind: MarkdownBlockKind.Numbered } => ReadingType.Body(new TextBlock
            {
                Text = block.Number.ToString(CultureInfo.CurrentCulture) + ".",
                Foreground = Ui.Brush("Ag1MutedForegroundBrush"),
                VerticalAlignment = VerticalAlignment.Top,
            }),
            _ => new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = block.Depth % 2 == 0 ? 5 : 7,
                Height = block.Depth % 2 == 0 ? 5 : 1.5,
                RadiusX = block.Depth % 2 == 0 ? 2.5 : 0,
                RadiusY = block.Depth % 2 == 0 ? 2.5 : 0,
                Fill = Ui.Brush("Ag1MutedForegroundBrush"),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(2, 0, 0, block.Depth % 2 == 0 ? 2 : 4),
            },
        };
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        if (block.Checked is not null)
        {
            mark.VerticalAlignment = VerticalAlignment.Bottom;
            mark.Margin = new Thickness(0, 0, 0, -2);
        }

        var column = new Grid { Width = Hanging, Height = 17 };
        column.Children.Add(mark);
        AutomationProperties.SetAccessibilityView(column, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return new InlineUIContainer { Child = column };
    }

    /// <summary>Puts the code surface behind the item's inline code.</summary>
    private void Mark(Item item)
    {
        Unmark(item);
        if (!item.Runs.Exists(static run => run.Run.Code))
        {
            return;
        }

        // A highlighter's ranges count the characters of the passage's runs only: no paragraph's end, line break or marker's
        // column counts (measured in the captures of 2026-12-03).
        int at = 0;
        foreach (Item before in _items.TakeWhile(other => !ReferenceEquals(other.Paragraph, item.Paragraph)))
        {
            at += Length(before.Paragraph.Inlines);
        }

        foreach (Inline inline in item.Paragraph.Inlines)
        {
            if (inline is Run code && item.Runs.Exists(run => run.Run.Code && run.Inlines.Contains(code)))
            {
                var range = new TextRange { StartIndex = at, Length = code.Text.Length };
                item.Ranges.Add(range);
                _code.Ranges.Add(range);
            }

            at += Length(inline);
        }

        Text.TextHighlighters.Remove(_code);
        Text.TextHighlighters.Add(_code);
    }

    private static int Length(InlineCollection inlines) => inlines.Sum(Length);

    private static int Length(Inline inline) => inline switch
    {
        Run run => run.Text.Length,
        Span span => Length(span.Inlines),
        _ => 0,
    };

    private void Unmark(Item item)
    {
        foreach (TextRange range in item.Ranges)
        {
            _code.Ranges.Remove(range);
        }

        item.Ranges.Clear();
    }

    /// <summary>One block of the passage: its paragraph, and the inlines each of its runs made.</summary>
    private sealed record Item(MarkdownBlock Block, Paragraph Paragraph)
    {
        public List<(MarkdownRun Run, IReadOnlyList<Inline> Inlines)> Runs { get; init; } = [];

        public List<TextRange> Ranges { get; init; } = [];
    }
}
