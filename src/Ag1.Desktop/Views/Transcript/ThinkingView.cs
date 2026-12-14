using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The model's reasoning as a fold (C17; v11; rows D-P8-117 and D-P8-123, the owner, 2026-12-05). Its header is one quiet line: "Thinking"
/// while it arrives, then "Thought" and, folded, its first words, with the app's small chevron after the words; a click, Enter or Space
/// changes it. While it arrives, the window of its newest lines shows under the header (<see cref="ThinkingWindowView"/>), or, collapsed,
/// one line of its latest words. Once it has ended it is folded or, unfolded, its whole text stands in the transcript's own flow at its
/// natural height, so the transcript scrolls and follows it as it follows an answer, and no box scrolls inside it. While the turn's running line would only say that the model thinks, the header says it instead, with the same tesseract mark in the
/// same place and the turn's time, so one place says it. Each chunk is added as a run of its own, so a long reasoning streams at the cost
/// of its chunks.
/// </summary>
internal sealed class ThinkingView : BlockView
{
    private const char Closed = (char)0xE76C;
    private const char Open = (char)0xE70D;

    private readonly Button _header;
    private readonly FontIcon _chevron = Ui.Glyph(Closed, 10, "Ag1SubtleForegroundBrush");
    private readonly Ag1.Desktop.Spinner.TesseractSpinner _ring = Ui.Spinner();
    private readonly TextBlock _title = Ui.Text("Ag1TextUiMedium", "Thought", "Ag1MutedForegroundBrush");
    private readonly TextBlock _elapsed = Ui.Text("Ag1TextMeta");
    private readonly TextBlock _preview = Ui.Text("Ag1TextUi", string.Empty, "Ag1SubtleForegroundBrush");
    private readonly TextBlock _latest = Ui.Text("Ag1TextUi", string.Empty, "Ag1SubtleForegroundBrush");
    private readonly TextBlock _text = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");
    private readonly ThinkingWindowView _window = new() { Visibility = Visibility.Collapsed };
    private readonly Border _rule;
    private DispatcherQueueTimer? _clock;
    private ScrollViewer? _scroller;

    public ThinkingView()
    {
        foreach (TextBlock line in (TextBlock[])[_preview, _latest])
        {
            line.TextWrapping = TextWrapping.NoWrap;
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            line.IsTextSelectionEnabled = false;
        }

        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_elapsed, FontNumeralAlignment.Tabular);
        _header = Header(HeaderLine());
        _header.Padding = new Thickness(0, 4, 8, 4);

        // The window, the latest words and the whole text stand where the reasoning's text begins, under the header's words.
        _window.Margin = new Thickness(20, 0, 8, 4);
        _latest.Margin = new Thickness(20, 0, 0, 4);
        _text.IsTextSelectionEnabled = true;
        _rule = new Border
        {
            BorderBrush = Ui.Brush("Ag1BorderBrush"),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(12, 0, 0, 0),
            Margin = new Thickness(4, 4, 0, 0),
            Child = _text,
        };
        var layout = new StackPanel();
        layout.Children.Add(_header);
        layout.Children.Add(_window);
        layout.Children.Add(_latest);
        layout.Children.Add(_rule);
        Children.Add(layout);
        _header.Click += (_, _) => (Block as ThinkingBlock)?.Toggle();
        Loaded += (_, _) =>
        {
            Clock();
            Watch(true);
        };
        Unloaded += (_, _) =>
        {
            _clock?.Stop();
            Watch(false);
        };
        SizeChanged += (_, _) => Seen();
    }

    protected override void Show(TranscriptBlock block)
    {
        var thought = (ThinkingBlock)block;
        thought.TextChanged -= OnText;
        thought.TextChanged += OnText;
        _text.Inlines.Clear();
        _text.Inlines.Add(new Run { Text = thought.Text });
        Changed(block, null);
    }

    protected override void Changed(TranscriptBlock block, string? property)
    {
        var thought = (ThinkingBlock)block;
        bool arriving = thought.IsArriving;
        bool windowed = arriving && thought.IsWindowed && thought.Length > 0;
        bool latest = arriving && !thought.IsWindowed && thought.Latest.Length > 0;
        if (string.Equals(property, nameof(ThinkingBlock.Latest), StringComparison.Ordinal) && latest == (_latest.Visibility == Visibility.Visible))
        {
            // Each chunk: only the line of latest words changes.
            _latest.Text = thought.Latest;
            return;
        }

        bool leads = thought.LeadSince is not null;
        _title.Text = arriving ? "Thinking" : "Thought";
        _preview.Text = arriving || thought.IsExpanded ? string.Empty : thought.Preview;
        _latest.Text = thought.Latest;
        _latest.Visibility = latest ? Visibility.Visible : Visibility.Collapsed;
        _window.Visibility = windowed ? Visibility.Visible : Visibility.Collapsed;
        _window.Follow(windowed ? thought : null);
        _ring.Visibility = leads ? Visibility.Visible : Visibility.Collapsed;
        _elapsed.Visibility = leads ? Visibility.Visible : Visibility.Collapsed;
        _chevron.Glyph = (thought.IsOpen ? Open : Closed).ToString();
        _rule.Visibility = !arriving && thought.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        string name = thought.IsOpen ? "Hide the thinking" : "Show the thinking";
        ToolTipService.SetToolTip(_header, name);
        AutomationProperties.SetAutomationId(_header, thought.AutomationId);
        AutomationProperties.SetName(_header, thought.AutomationName);
        AutomationProperties.SetHelpText(_header, name);
        AutomationProperties.SetAutomationId(_text, thought.AutomationId + ".text");
        AutomationProperties.SetAutomationId(_latest, thought.AutomationId + ".latest");
        AutomationProperties.SetAutomationId(_window, thought.AutomationId + ".window");
        Clock();
        Seen();
    }

    protected override void Release(TranscriptBlock block)
    {
        var thought = (ThinkingBlock)block;
        thought.TextChanged -= OnText;

        // A view that lets its block go no longer shows its header.
        thought.Seen(false);
        _clock?.Stop();
        _window.Follow(null);
    }

    /// <summary>Follows the transcript's scroller while the view is on screen, to tell whether its header is in view.</summary>
    private void Watch(bool on)
    {
        if (_scroller is { } old)
        {
            old.ViewChanged -= OnScrolled;
            _scroller = null;
        }

        if (!on)
        {
            return;
        }

        DependencyObject? up = VisualTreeHelper.GetParent(this);
        while (up is not null and not ScrollViewer)
        {
            up = VisualTreeHelper.GetParent(up);
        }

        _scroller = up as ScrollViewer;
        if (_scroller is { } scroller)
        {
            scroller.ViewChanged += OnScrolled;
        }

        Seen();
    }

    private void OnScrolled(object? sender, ScrollViewerViewChangedEventArgs args) => Seen();

    /// <summary>
    /// Tells the block whether its header is in the transcript's view, while it arrives: an unfolded reasoning followed to its end has its
    /// header above the view, and then the running line says that the model thinks, so the mark and the time are always on screen.
    /// </summary>
    private void Seen()
    {
        if (Block is not ThinkingBlock { IsArriving: true } thought || _scroller is not { } scroller || !IsLoaded)
        {
            return;
        }

        double top = _header.TransformToVisual(scroller).TransformPoint(default).Y;
        thought.Seen(top + _header.ActualHeight > 0 && top < scroller.ViewportHeight);
    }

    /// <summary>The header's line: the mark's place, the words, the turn's time while it leads, the chevron, and the first words once folded.</summary>
    private Grid HeaderLine()
    {
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        _title.VerticalAlignment = VerticalAlignment.Center;
        _elapsed.VerticalAlignment = VerticalAlignment.Center;
        _chevron.VerticalAlignment = VerticalAlignment.Center;
        words.Children.Add(_title);
        words.Children.Add(_elapsed);
        words.Children.Add(_chevron);

        // The mark stands where the running line's stands, so that it does not move when the line hands it over.
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.Children.Add(_ring);
        Grid.SetColumn(words, 1);
        Grid.SetColumn(_preview, 2);
        _preview.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(words);
        line.Children.Add(_preview);
        return line;
    }

    /// <summary>The turn's time on the header, each second while the header leads and is on screen.</summary>
    private void Clock()
    {
        if (Block is not ThinkingBlock { LeadSince: { } since } || !IsLoaded)
        {
            _clock?.Stop();
            return;
        }

        _elapsed.Text = StatusView.Clock(since);
        if (_clock is null)
        {
            _clock = DispatcherQueue.CreateTimer();
            _clock.Interval = TimeSpan.FromSeconds(1);
            _clock.IsRepeating = true;
            _clock.Tick += (_, _) => Clock();
        }

        if (!_clock.IsRunning)
        {
            _clock.Start();
        }
    }

    private void OnText(object? sender, TextAppendedEventArgs args)
    {
        if (_window.Visibility == Visibility.Visible)
        {
            if (args.Appended is null)
            {
                _window.Replaced();
            }
            else
            {
                _window.More();
            }
        }

        if (args.Appended is { } chunk)
        {
            _text.Inlines.Add(new Run { Text = chunk });
            return;
        }

        _text.Inlines.Clear();
        _text.Inlines.Add(new Run { Text = (sender as ThinkingBlock)?.Text ?? string.Empty });
    }
}
