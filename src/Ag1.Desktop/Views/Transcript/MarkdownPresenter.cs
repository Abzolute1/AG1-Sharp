using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A <see cref="MarkdownDocument"/> as native text (v11 stage B, audit D1 and D10): its blocks laid out as passages of
/// selectable text, code blocks, tables and rules, one after another. When the document changes it redraws from the first block
/// that changed, and that block itself in place when it is the same kind of block, so a streaming paragraph grows by its new
/// words and a streaming code block by its new lines; nothing before it is touched. Each part's automation id is the prefix it
/// is given and its number. A picture the text names stands where it is named (images out of 2026-12-05), drawn from the shelf of
/// what the Host kept, which is shown again when it changes, as when the answer is recorded.
/// </summary>
internal sealed class MarkdownPresenter
{
    private readonly StackPanel _panel = new() { Spacing = 12 };
    private readonly List<Segment> _segments = [];
    private readonly List<MarkdownBlock> _shown = [];
    private MarkdownDocument? _document;
    private string _prefix = string.Empty;
    private PictureShelf _shelf = PictureShelf.Arriving;

    public FrameworkElement Element => _panel;

    /// <summary>Shows <paramref name="document"/>, following it as it changes, its parts named from <paramref name="prefix"/>.</summary>
    public void Show(MarkdownDocument document, string prefix, PictureShelf? pictures = null)
    {
        bool newShelf = pictures is not null && !pictures.Same(_shelf);
        _shelf = pictures ?? _shelf;
        if (!ReferenceEquals(document, _document))
        {
            Release();
            _document = document;
            _prefix = prefix;
            _panel.Children.Clear();
            _segments.Clear();
            _shown.Clear();
            document.Changed += OnChanged;
            Update(0);
            return;
        }

        if (!string.Equals(prefix, _prefix, StringComparison.Ordinal))
        {
            _prefix = prefix;
            Name();
        }

        if (newShelf)
        {
            for (int index = 0; index < _segments.Count; index++)
            {
                _segments[index].Picture?.Show(Find(_shown[_segments[index].Start]), Id(index));
            }
        }
    }

    /// <summary>The picture a block names, as the shelf has it.</summary>
    private AnswerPicture Find(MarkdownBlock block) =>
        block.Runs is [{ } run, ..] ? _shelf.Find(run.Text, run.Target ?? string.Empty) : new AnswerPicture(string.Empty, string.Empty, Problem: Contracts.Model.AnswerPictureWords.NotKept);

    /// <summary>Stops following the document, as when the view is recycled for another block.</summary>
    public void Release()
    {
        if (_document is { } document)
        {
            document.Changed -= OnChanged;
            _document = null;
        }
    }

    private void OnChanged(object? sender, MarkdownChangedEventArgs args) => Update(args.First);

    private void Update(int first)
    {
        if (_document is not { } document)
        {
            return;
        }

        IReadOnlyList<MarkdownBlock> blocks = document.Blocks;
        int next = Cut(Math.Min(first, _shown.Count), blocks);
        for (int index = next; index < blocks.Count; index++)
        {
            Append(index, blocks[index]);
        }

        Name();
    }

    /// <summary>Takes away what is shown from block <paramref name="first"/> on, changing that block in place when it can; returns the first block still to add.</summary>
    private int Cut(int first, IReadOnlyList<MarkdownBlock> blocks)
    {
        if (first >= _shown.Count)
        {
            return _shown.Count;
        }

        int at = _segments.FindLastIndex(segment => segment.Start <= first);
        for (int index = _segments.Count - 1; index > at; index--)
        {
            _panel.Children.Remove(_segments[index].Element);
            _segments.RemoveAt(index);
        }

        Segment segment = _segments[at];
        int local = first - segment.Start;
        bool kept = first < blocks.Count && Update(segment, at, local, _shown[first], blocks[first]);
        _shown.RemoveRange(first, _shown.Count - first);
        if (kept)
        {
            segment.Count = local + 1;
            _shown.Add(blocks[first]);
            return first + 1;
        }

        if (segment.Passage is { } passage && local > 0)
        {
            passage.Trim(local);
            segment.Count = local;
        }
        else
        {
            _panel.Children.Remove(segment.Element);
            _segments.RemoveAt(at);
        }

        return first;
    }

    private bool Update(Segment segment, int at, int local, MarkdownBlock shown, MarkdownBlock block)
    {
        if (segment.Passage is { } passage)
        {
            passage.Trim(local + 1);
            return passage.Accepts(block) && passage.TryUpdate(local, block, Id(at));
        }

        if (block.Kind != shown.Kind || block.Depth != shown.Depth || block.Quote != shown.Quote)
        {
            return false;
        }

        segment.Code?.Show(block, Id(at));
        segment.Picture?.Show(Find(block), Id(at));
        if (block.Table is { } table)
        {
            segment.Table?.Show(table, Id(at));
        }

        return true;
    }

    private void Append(int index, MarkdownBlock block)
    {
        if (_segments.Count > 0 && _segments[^1].Passage is { } passage && passage.Accepts(block))
        {
            passage.Add(block, Id(_segments.Count - 1));
            _segments[^1].Count++;
            _shown.Add(block);
            return;
        }

        string id = Id(_segments.Count);
        Segment segment;
        if (PassageSegment.Takes(block))
        {
            var text = new PassageSegment(block.Quote > 0);
            text.Add(block, id);
            segment = new Segment(text.Element, index) { Passage = text };
        }
        else if (block.Kind == MarkdownBlockKind.Code)
        {
            var code = new CodeView();
            code.Show(block, id);
            segment = new Segment(code.Element, index) { Code = code };
        }
        else if (block.Kind == MarkdownBlockKind.Image)
        {
            var picture = new PictureSlot();
            picture.Show(Find(block), id);
            segment = new Segment(picture.Element, index) { Picture = picture };
        }
        else if (block.Table is { } table)
        {
            var grid = new TableView();
            grid.Show(table, id);
            segment = new Segment(grid.Element, index) { Table = grid };
        }
        else
        {
            Border rule = Ui.Rule();
            rule.Margin = new Thickness(0, 4, 0, 4);
            segment = new Segment(rule, index);
        }

        if (!PassageSegment.Takes(block) && block.Depth > 0)
        {
            segment.Element.Margin = new Thickness(block.Depth * 24, segment.Element.Margin.Top, 0, segment.Element.Margin.Bottom);
        }

        _segments.Add(segment);
        _panel.Children.Add(segment.Element);
        _shown.Add(block);
    }

    private void Name()
    {
        for (int index = 0; index < _segments.Count; index++)
        {
            _segments[index].Passage?.Name(Id(index));
            _segments[index].Code?.Rename(Id(index));
            _segments[index].Table?.Rename(Id(index));
        }
    }

    private string Id(int segment) => string.Create(CultureInfo.InvariantCulture, $"{_prefix}.{segment}");

    /// <summary>One part: a passage, a code block, a table or a rule, and the blocks it shows.</summary>
    private sealed class Segment(FrameworkElement element, int start)
    {
        public FrameworkElement Element { get; } = element;

        public int Start { get; } = start;

        public int Count { get; set; } = 1;

        public PassageSegment? Passage { get; init; }

        public CodeView? Code { get; init; }

        public TableView? Table { get; init; }

        public PictureSlot? Picture { get; init; }
    }

    /// <summary>The place of one picture, redrawn only when what it shows changed.</summary>
    private sealed class PictureSlot
    {
        private AnswerPicture? _shown;
        private string _id = string.Empty;

        public Border Element { get; } = new() { HorizontalAlignment = HorizontalAlignment.Left };

        public void Show(AnswerPicture picture, string id)
        {
            if (picture.Equals(_shown) && string.Equals(id, _id, StringComparison.Ordinal))
            {
                return;
            }

            (_shown, _id) = (picture, id);
            Element.Child = PictureViews.Of(picture, id);
        }
    }
}
