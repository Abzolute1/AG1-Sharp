using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A code block of an answer (C15; v11 stage B): a header with its language and, on hover or keyboard focus, a button that
/// copies exactly the code; the code in Geist Mono, highlighted in weights and three greys, never a hue; long lines scroll
/// inside the block and never widen the column. As code streams, only its new lines are tokenised and added.
/// </summary>
internal sealed class CodeView
{
    private const int NameLength = 400;

    private readonly TextBlock _code;
    private readonly TextBlock _language;
    private readonly CopyAction _copy = new("Copy this code", "Copied this code");
    private readonly List<Line> _lines = [];
    private readonly ScrollViewer _body;
    private readonly SvgFigure _figure = new();
    private readonly Button _fold = new() { Style = Ui.Style("Ag1QuietButton"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 4, 0) };
    private bool _folded;
    private CodeHighlighter _highlighter = CodeHighlighter.For(string.Empty);
    private string _shownLanguage = "\0";
    private string _shown = string.Empty;

    public CodeView()
    {
        _code = ReadingType.Block(new TextBlock
        {
            Style = Ui.Style("Ag1TextCode"),
            TextWrapping = TextWrapping.NoWrap,
            IsTextSelectionEnabled = true,
            Padding = new Thickness(12, 8, 12, 12),
        });
        _language = Ui.Text("Ag1TextCaption", string.Empty, "Ag1SubtleForegroundBrush");
        _language.VerticalAlignment = VerticalAlignment.Center;

        var header = new Grid { Height = 32, Padding = new Thickness(12, 0, 4, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(_language);
        _fold.Click += (_, _) => Fold(!_folded);
        Grid.SetColumn(_fold, 1);
        header.Children.Add(_fold);
        Grid.SetColumn(_copy.Button, 2);
        header.Children.Add(_copy.Button);

        _body = new ScrollViewer
        {
            Content = _code,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsTabStop = false,
        };

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Border rule = Ui.Rule();
        rule.VerticalAlignment = VerticalAlignment.Bottom;
        layout.Children.Add(header);
        layout.Children.Add(rule);
        Grid.SetRow(_figure.Element, 1);
        layout.Children.Add(_figure.Element);
        Grid.SetRow(_body, 2);
        layout.Children.Add(_body);
        Element = Ui.Block(layout);
        Element.Background = Ui.Brush("Ag1CodeSurfaceBrush");
        HoverReveal.Attach(Element, _copy.Button);
    }

    public Border Element { get; }

    /// <summary>Shows <paramref name="block"/>'s code; the code text is <paramref name="id"/> and its copy button <c>{id}.copy</c>.</summary>
    public void Show(MarkdownBlock block, string id)
    {
        if (!string.Equals(block.Language, _shownLanguage, StringComparison.Ordinal))
        {
            _shownLanguage = block.Language;
            _highlighter = CodeHighlighter.For(block.Language);
            _language.Text = block.Language.Length > 0 ? block.Language : "code";
            Clear();
        }

        string code = block.Code;
        if (!code.StartsWith(_shown, StringComparison.Ordinal))
        {
            Clear();
        }

        string[] lines = code.Split('\n');
        int keep = Math.Max(0, Math.Min(_lines.Count - 1, lines.Length));
        for (int index = _lines.Count - 1; index >= keep; index--)
        {
            foreach (Inline inline in _lines[index].Inlines)
            {
                _code.Inlines.Remove(inline);
            }

            _lines.RemoveAt(index);
        }

        int state = keep == 0 ? 0 : _lines[keep - 1].After;
        for (int index = keep; index < lines.Length; index++)
        {
            var inlines = new List<Inline>();
            if (index > 0)
            {
                inlines.Add(new LineBreak());
            }

            foreach (CodeToken token in _highlighter.Line(lines[index], ref state))
            {
                inlines.Add(Styled(new Run { Text = lines[index].Substring(token.Start, token.Length) }, token.Kind));
            }

            foreach (Inline inline in inlines)
            {
                _code.Inlines.Add(inline);
            }

            _lines.Add(new Line(inlines, state));
        }

        _shown = code;
        string said = (block.Language.Length > 0 ? block.Language + " code: " : "Code: ") + (code.Length <= NameLength ? code : code[..NameLength] + "…");
        AutomationProperties.SetAutomationId(_code, id);
        AutomationProperties.SetName(_code, said);
        _copy.Bind(id + ".copy", () => _shown);

        // A drawing is drawn above its code once it is whole, and its code folds under it (images of 2026-12-04).
        bool wasDrawn = _figure.Drawn;
        _figure.Show(SvgFigure.Takes(block) ? code : string.Empty, id);
        if (_figure.Drawn != wasDrawn)
        {
            Fold(_figure.Drawn);
        }

        _fold.Visibility = _figure.Drawn ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_fold, id + ".fold");
    }

    /// <summary>Folds the code under its drawing, or opens it again.</summary>
    private void Fold(bool folded)
    {
        _folded = folded;
        _body.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        _fold.Content = folded ? "Show code" : "Hide code";
    }

    /// <summary>Gives the code text the automation id <paramref name="id"/>, and its copy button <c>{id}.copy</c>.</summary>
    public void Rename(string id)
    {
        AutomationProperties.SetAutomationId(_code, id);
        AutomationProperties.SetAutomationId(_copy.Button, id + ".copy");
    }

    private void Clear()
    {
        _code.Inlines.Clear();
        _lines.Clear();
        _shown = string.Empty;
    }

    private static Run Styled(Run run, CodeTokenKind kind)
    {
        switch (kind)
        {
            case CodeTokenKind.Keyword:
                run.FontFamily = Theming.LiveAppearance.Code(Microsoft.UI.Text.FontWeights.SemiBold);
                run.FontWeight = FontWeights.SemiBold;
                break;
            case CodeTokenKind.Quoted or CodeTokenKind.Punctuation:
                run.Foreground = Ui.Brush("Ag1MutedForegroundBrush");
                break;
            case CodeTokenKind.Comment:
                run.Foreground = Ui.Brush("Ag1SubtleForegroundBrush");
                break;
        }

        return run;
    }

    /// <summary>One line of code: the inlines it made, its line break first, and what it left open for the next.</summary>
    private sealed record Line(IReadOnlyList<Inline> Inlines, int After);
}
