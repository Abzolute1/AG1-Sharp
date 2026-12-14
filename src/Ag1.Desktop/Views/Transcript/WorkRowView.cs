using System.ComponentModel;
using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// One row of the work list (Session-v11; the owner's step list of 2026-12-03): 40 px, one plain sentence in the muted grey at
/// regular weight, a small chevron after it, a faint line under it. While its call runs, a quiet ring and the time it has run sit at
/// its end; a call that did not finish says so there in a word. Clicked, it opens its detail in place under it: the diff, the
/// command, the pattern, the pages, and the reason in words; for a command, a search or a read, what it gave under that, in the code
/// face on the code surface, its place (a hit's file and line, a line's number) in a quiet column, at most a screenful high and
/// scrolling inside the row. No colour but a diff's plus and minus signs' own greys.
/// </summary>
internal sealed class WorkRowView
{
    private const string Closed = "";
    private const string Open = "";

    private readonly Button _button;
    private readonly Run _text = new();
    private readonly Run _chevron = new() { FontFamily = Ui.Icons, FontSize = 9 };
    private readonly TextBlock _trail = Ui.Text("Ag1TextMeta");
    private readonly Ag1.Desktop.Spinner.TesseractSpinner _ring = Ui.Spinner();
    private readonly StackPanel _details = new() { Spacing = 8, Padding = new Thickness(16, 0, 16, 12) };
    private readonly TextBlock _note = Ui.Text("Ag1TextCaption");
    private readonly TextBlock _code = Ui.Text("Ag1TextCodeSmall", string.Empty, "Ag1MutedForegroundBrush");
    private readonly Border _codeBox;
    private readonly StackPanel _lines = new();
    private readonly Border _linesBox;
    private readonly Button _more;
    private readonly StackPanel _sources = new() { Spacing = 4 };
    private readonly StackPanel _marks = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private IReadOnlyList<SiteMark>? _drawnMarks;
    private readonly StackPanel _pictures = new() { Spacing = 8, Padding = new Thickness(16, 0, 16, 12), Visibility = Visibility.Collapsed };
    private IReadOnlyList<AnswerPicture>? _drawnPictures;
    private string _drawnMore = string.Empty;
    private readonly Border _rule = new() { Height = 1, Background = Ui.Brush("Ag1CardBrush") };
    private readonly TextBlock _resultHeading = Ui.Text("Ag1TextCaption", string.Empty, "Ag1MutedForegroundBrush");
    private readonly TextBlock _places = Ui.Text("Ag1TextCodeSmall", string.Empty, "Ag1SubtleForegroundBrush");
    private readonly TextBlock _output = Ui.Text("Ag1TextCodeSmall", string.Empty, "Ag1MutedForegroundBrush");
    private readonly ScrollViewer _resultScroll = new()
    {
        MaxHeight = 320,
        HorizontalScrollMode = ScrollMode.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollMode = ScrollMode.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        IsTabStop = false,
    };

    private readonly Border _resultBox;
    private readonly Button _resultMore = new() { Style = Ui.Style("Ag1CompactButton"), Foreground = Ui.Brush("Ag1SubtleForegroundBrush"), Margin = new Thickness(-8, 4, 0, 0) };
    private readonly TextBlock _resultNote = Ui.Text("Ag1TextCaption");
    private IReadOnlyList<WorkResultLine>? _drawnResult;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;
    private WorkRow? _row;
    private IReadOnlyList<DiffLine>? _drawn;

    public WorkRowView()
    {
        var sentence = new TextBlock
        {
            FontFamily = Ui.Font("Ag1InterfaceFont"),
            FontSize = 14,
            LineHeight = 20,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        sentence.Inlines.Add(_text);
        sentence.Inlines.Add(new Run { Text = "  " });
        sentence.Inlines.Add(_chevron);
        _chevron.Foreground = Ui.Brush("Ag1DisabledForegroundBrush");

        var trail = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(_marks, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        trail.Children.Add(_marks);
        trail.Children.Add(_ring);
        trail.Children.Add(_trail);
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_trail, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular);

        var line = new Grid { ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(trail, 1);
        line.Children.Add(sentence);
        line.Children.Add(trail);
        _button = new Button { Style = Ui.Style("Ag1ListRowButton"), Content = line, Height = 40 };
        _button.Click += (_, _) => _row?.Toggle();

        _note.IsTextSelectionEnabled = true;
        _code.TextWrapping = TextWrapping.Wrap;
        _code.IsTextSelectionEnabled = true;
        _codeBox = Surface(_code);
        _more = new Button { Style = Ui.Style("Ag1CompactButton"), Foreground = Ui.Brush("Ag1SubtleForegroundBrush") };
        _more.Click += (_, _) => _row?.ToggleLines();
        // The lines run edge to edge of their box, so that each change's wash reaches both sides; a long line scrolls sideways.
        var diff = new StackPanel();
        diff.Children.Add(DiffLines.Sideways(_lines));
        _more.Margin = new Thickness(16, 4, 0, 0);
        diff.Children.Add(_more);
        _linesBox = Surface(diff);
        _linesBox.Padding = new Thickness(0, 8, 0, 8);
        _details.Children.Add(_linesBox);
        _details.Children.Add(_codeBox);
        _resultBox = ResultBox();
        _details.Children.Add(_resultHeading);
        _details.Children.Add(_resultBox);
        _details.Children.Add(_resultNote);
        _details.Children.Add(_sources);
        _details.Children.Add(_note);

        var panel = new StackPanel();
        panel.Children.Add(_button);
        panel.Children.Add(_pictures);
        panel.Children.Add(_details);
        panel.Children.Add(_rule);
        Element = panel;
        Element.Unloaded += (_, _) => _timer?.Stop();
        Element.Loaded += (_, _) => Clock();
    }

    public StackPanel Element { get; }

    /// <summary>Rounds the row to the frame's corners when it is first or last, and draws the line under all but the last.</summary>
    public void Place(bool first, bool last)
    {
        _button.CornerRadius = new CornerRadius(first ? 10 : 0, first ? 10 : 0, last && !(_row?.IsExpanded ?? false) ? 10 : 0, last && !(_row?.IsExpanded ?? false) ? 10 : 0);
        _rule.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Bind(WorkRow row)
    {
        if (!ReferenceEquals(row, _row))
        {
            Unbind();
            _row = row;
            row.PropertyChanged += OnChanged;
        }

        Show(row);
    }

    public void Unbind()
    {
        if (_row is { } row)
        {
            row.PropertyChanged -= OnChanged;
            _row = null;
        }

        _timer?.Stop();
    }

    /// <summary>
    /// What the step gave: the places and the lines as two columns of one height each, so that a long result costs two texts, not a row
    /// each; at most 320 px high, scrolling inside the row; the step to show more under them.
    /// </summary>
    private Border ResultBox()
    {
        foreach (TextBlock column in (TextBlock[])[_places, _output])
        {
            column.TextWrapping = TextWrapping.NoWrap;
            column.IsTextSelectionEnabled = true;
        }

        var columns = new Grid { ColumnSpacing = 16 };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_output, 1);
        columns.Children.Add(_places);
        columns.Children.Add(_output);
        _resultScroll.Content = columns;
        _resultMore.Click += (_, _) => _row?.ToggleResultLines();
        _resultNote.IsTextSelectionEnabled = true;
        _resultNote.TextWrapping = TextWrapping.Wrap;
        var result = new StackPanel();
        result.Children.Add(_resultScroll);
        result.Children.Add(_resultMore);
        return Surface(result);
    }

    private static Border Surface(UIElement child) => new()
    {
        Background = Ui.Brush("Ag1CodeSurfaceBrush"),
        BorderBrush = Ui.Brush("Ag1CardBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(12, 8, 12, 8),
        Child = child,
    };

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_row is { } row)
        {
            Show(row);
        }
    }

    private void Show(WorkRow row)
    {
        Element.Visibility = row.IsFolded ? Visibility.Collapsed : Visibility.Visible;
        _text.Text = row.Text;
        _chevron.Text = row.IsExpanded ? Open : Closed;
        ToolTipService.SetToolTip(_button, row.Text);
        AutomationProperties.SetAutomationId(_button, row.AutomationId);
        AutomationProperties.SetName(_button, row.AutomationName);
        _ring.Visibility = row.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        Trail(row);
        Clock();
        if (!ReferenceEquals(_drawnMarks, row.Marks) || !string.Equals(_drawnMore, row.MarksMore, StringComparison.Ordinal))
        {
            // A web step's sites, live: a mark appears as each site is contacted, and its icon replaces its letter as it arrives.
            (_drawnMarks, _drawnMore) = (row.Marks, row.MarksMore);
            SiteIcons.Marks(_marks, row.Marks, row.MarksMore);
        }

        if (!ReferenceEquals(_drawnPictures, row.Pictures))
        {
            // The pictures an MCP tool gave, shown with its call whether its row is open or not (images out of 2026-12-05, D-P8-111).
            _drawnPictures = row.Pictures;
            _pictures.Children.Clear();
            for (int index = 0; index < row.Pictures.Count; index++)
            {
                _pictures.Children.Add(PictureViews.Of(row.Pictures[index], string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{row.AutomationId}.image{index + 1}"), 320, 240));
            }

            _pictures.Visibility = row.Pictures.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        _details.Visibility = row.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (row.IsExpanded)
        {
            Detail(row);
        }
    }

    private void Trail(WorkRow row)
    {
        _trail.Text = row.IsRunning ? row.Elapsed(TimeProvider.System.GetUtcNow()) : row.State;
        _trail.Visibility = _trail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Counts a running row's time each second while it is in view; nothing for a row that ended.</summary>
    private void Clock()
    {
        if (_row is not { IsRunning: true } || !Element.IsLoaded)
        {
            _timer?.Stop();
            return;
        }

        if (_timer is null)
        {
            _timer = Element.DispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.IsRepeating = true;
            _timer.Tick += (_, _) =>
            {
                if (_row is { } row)
                {
                    Trail(row);
                }
            };
        }

        _timer.Start();
    }

    private void Detail(WorkRow row)
    {
        _note.Text = row.Note;
        _note.Visibility = row.Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _codeBox.Visibility = row.DetailKind == WorkDetailKind.Code && row.Code.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _code.Text = row.Code;
        AutomationProperties.SetAutomationId(_code, row.AutomationId + ".detail");
        _linesBox.Visibility = row.DetailKind == WorkDetailKind.Diff ? Visibility.Visible : Visibility.Collapsed;
        if (row.DetailKind == WorkDetailKind.Diff && !ReferenceEquals(_drawn, row.Lines))
        {
            _drawn = row.Lines;
            _lines.Children.Clear();
            foreach (DiffLine line in row.Lines)
            {
                _lines.Children.Add(DiffLines.Line(line));
            }
        }

        _more.Content = row.More;
        _more.Visibility = row.More.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_more, row.AutomationId + ".more");
        Result(row);
        Sources(row);
    }

    /// <summary>
    /// What the step gave: while it is read, a quiet line that says so; then how it ended or what it found, its lines in the code face, a
    /// step to show more, and what else to know; why it could not be read when it could not.
    /// </summary>
    private void Result(WorkRow row)
    {
        _resultHeading.Text = row.ResultHeading;
        _resultHeading.Visibility = row.ResultHeading.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_resultHeading, row.AutomationId + ".result.heading");
        AutomationProperties.SetLiveSetting(_resultHeading, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _resultNote.Text = row.ResultNote;
        _resultNote.Visibility = row.ResultNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_resultNote, row.AutomationId + ".result.note");
        bool lines = row.ResultState == WorkResultState.Shown && row.ResultLines.Count > 0;
        _resultBox.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
        _resultMore.Content = row.ResultMore;
        _resultMore.Visibility = row.ResultMore.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_resultMore, row.AutomationId + ".result.more");
        AutomationProperties.SetAutomationId(_output, row.AutomationId + ".result");
        if (!lines || ReferenceEquals(_drawnResult, row.ResultLines))
        {
            return;
        }

        _drawnResult = row.ResultLines;
        bool placed = row.ResultLines.Any(static line => line.Place.Length > 0);
        _places.Visibility = placed ? Visibility.Visible : Visibility.Collapsed;
        _places.TextAlignment = row.ResultLines.All(static line => line.Place.All(char.IsAsciiDigit)) ? TextAlignment.Right : TextAlignment.Left;
        _places.Text = placed ? string.Join('\n', row.ResultLines.Select(static line => line.Place)) : string.Empty;
        _output.Text = string.Join('\n', row.ResultLines.Select(static line => line.Text));
        AutomationProperties.SetName(_output, row.ResultHeading);

        // Output is the end of what a command wrote: its last line is in view, as a terminal leaves it.
        _resultScroll.UpdateLayout();
        _resultScroll.ChangeView(0, placed ? 0 : _resultScroll.ScrollableHeight, null, disableAnimation: true);
    }

    /// <summary>A web call's pages (C21): each site's icon, the page's title and its host; a click says where it goes before it opens.</summary>
    private void Sources(WorkRow row)
    {
        _sources.Children.Clear();
        _sources.Visibility = row.DetailKind == WorkDetailKind.Sources ? Visibility.Visible : Visibility.Collapsed;
        for (int index = 0; index < row.Sources.Count && row.DetailKind == WorkDetailKind.Sources; index++)
        {
            SourceItem source = row.Sources[index];
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = Ui.Text("Ag1TextUi", source.Title, "Ag1MutedForegroundBrush");
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            words.Children.Add(title);
            words.Children.Add(Ui.Text("Ag1TextMeta", source.ShownHost));
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(SiteIcons.Round(source, ringed: false));
            content.Children.Add(words);
            var card = new Button { Style = Ui.Style("Ag1QuietButton"), Content = content, Padding = new Thickness(8, 4, 8, 4), IsEnabled = source.CanOpen };
            AutomationProperties.SetAutomationId(card, string.Create(CultureInfo.InvariantCulture, $"{row.AutomationId}.source.{index}"));
            AutomationProperties.SetName(card, source.AccessibleName);
            card.Click += (_, _) => LinkFlyout.Show(card, source.Address);
            _sources.Children.Add(card);
        }
    }
}
