using Ag1.Desktop.Presentation.Approvals;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Approvals;

/// <summary>
/// The approval card (design spec §7.10, P6.4 contracts 4 and 9 (j); the owner's decisions of 2026-12-13: "I don't want a huge UI
/// popup when I'm working", "default is ALWAYS small"). Small, it is one row about the composer's height: a chevron, the amber sign when
/// the session read outside content, one line of what is asked (<see cref="ApprovalCard.SmallLine"/>), the time left only in its last
/// minute, and the answers at the right, the one that runs once the only strong one. The chevron, the line or Alt+D opens the whole card
/// above that row in one opening: the title, the thing asked about whole, the line of why, the rights and warning lines, the quiet facts
/// and everything that was under Details, scrolling together, with "Show more" while something is unread; the same control makes it
/// small again. Every card opens small under "Approval cards: Small" and whole under Full (<see cref="ApprovalCard.IsOpen"/>); nothing
/// remembers it. It keeps no state of its own beyond the controls and the card.
/// </summary>
internal sealed class ApprovalSheet
{
    /// <summary>The height the opened words stop at; past it they scroll, and nothing is cut.</summary>
    private const double OpenHeight = 420;

    private readonly Dictionary<int, FrameworkElement> _blocks = [];
    private readonly StackPanel _details = new() { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Grid _opened = new();
    private TextBlock? _place;

    public ApprovalSheet(ApprovalViewModel request, string position)
    {
        Request = request;
        Card = new ApprovalCard(request);
        Scroller = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = OpenHeight };
        AutomationProperties.SetAutomationId(Scroller, "approval.request");
        AutomationProperties.SetName(Scroller, "The request, in full");
        (string approve, string forSession, string deny) = ApprovalWords.Answers(request.Request);
        Deny = Answer(deny, "Esc", "approval.deny", deny + " (Esc)", "Ag1TextButton", "Escape");
        Approve = Answer(approve, "Alt+A", "approval.approve", approve + " (Alt+A)", "Ag1PrimaryButton", "Alt+A");
        ForSession = Answer(forSession, string.Empty, "approval.for-session", forSession, "Ag1SecondaryButton", string.Empty);
        ForSession.Visibility = forSession.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        More = new Button { Style = Style("Ag1ChipButton"), Content = "Show more" };
        AutomationProperties.SetAutomationId(More, "approval.more");
        AutomationProperties.SetName(More, "Scroll the request down by one screen");
        More.Click += (_, _) => Scroller.ChangeView(null, Scroller.VerticalOffset + (Scroller.ViewportHeight * 0.9), null, disableAnimation: true);
        Line = ApprovalFields.Text(Card.SmallLine, "Ag1TextUi", "Ag1ForegroundBrush");
        Line.TextWrapping = TextWrapping.NoWrap;
        Line.TextTrimming = TextTrimming.CharacterEllipsis;
        Line.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(Line, "approval.line");
        AutomationProperties.SetName(Line, Card.SmallLine);
        Sign = ApprovalFields.Text("\uE7BA", "Ag1TextUi", "Ag1WarningBrush");
        Sign.FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
        Sign.VerticalAlignment = VerticalAlignment.Center;
        Sign.Visibility = Card.HasSign ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(Sign, "approval.sign");
        AutomationProperties.SetName(Sign, Card.Warning);
        ToolTipService.SetToolTip(Sign, Card.Warning);
        Details = new DisclosureButton(Sign, Line) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 0, Height = 28, Padding = new Thickness(6, 0, 8, 0) };
        AutomationProperties.SetAutomationId(Details, "approval.details");
        AutomationProperties.SetName(Details, (Card.HasSign ? Card.Warning + " " : string.Empty) + Card.SmallLine + ". Open the whole card (Alt+D)");
        ToolTipService.SetToolTip(Details, (Card.HasSign ? Card.Warning + "\n" : string.Empty) + "Open or close the whole card (Alt+D)");
        Details.Toggled += open => Card.IsOpen = open;
        Card.PropertyChanged += (_, _) =>
        {
            _opened.Visibility = Card.IsOpen ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };
        Copy = ApprovalFields.CopyControl(request.FullDigest, "approval.copy-digest", "Copy the request's fingerprint");
        ReadHint = Caption(string.Empty, "approval.read-hint");
        Countdown = Caption(request.Countdown, "approval.countdown");
        Countdown.Foreground = Brush("Ag1ForegroundBrush");
        TimeLeft = Caption(request.TimeLeft, "approval.time-left");
        TimeLeft.TextWrapping = TextWrapping.NoWrap;
        TimeLeft.FontFamily = (FontFamily)Application.Current.Resources["Ag1CodeFont"];
        TimeLeft.Foreground = Brush("Ag1SubtleForegroundBrush");
        SmallTime = Caption(string.Empty, "approval.small-time");
        SmallTime.TextWrapping = TextWrapping.NoWrap;
        SmallTime.VerticalAlignment = VerticalAlignment.Center;
        SmallTime.FontFamily = TimeLeft.FontFamily;
        SmallTime.Foreground = Brush("Ag1SubtleForegroundBrush");

        // Spoken at 60 s and 10 s and at expiry, not drawn: the title row already shows the time (C41).
        Announcer = Caption(string.Empty, "approval.announcement");
        Announcer.Opacity = 0;
        Announcer.Height = 0;
        AutomationProperties.SetLiveSetting(Announcer, AutomationLiveSetting.Polite);
        Root = Layout(position);
        Details.IsExpanded = Card.IsOpen;
        _opened.Visibility = Card.IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The request drawn.</summary>
    public ApprovalViewModel Request { get; }

    /// <summary>What the card says, and whether it is opened: made new for every sheet, so every card opens as the setting says.</summary>
    public ApprovalCard Card { get; }

    /// <summary>The sheet itself: the surface, its hairline and its corners.</summary>
    public Border Root { get; }

    /// <summary>The viewer of the words and Details: the only part that scrolls.</summary>
    public ScrollViewer Scroller { get; }

    /// <summary>The blocks of the fields to read, in the request's order of <see cref="ApprovalViewModel.Fields"/>.</summary>
    public IReadOnlyList<FrameworkElement> FieldBlocks => [.. Enumerable.Range(0, Request.Fields.Count).Select(index => _blocks[index])];

    /// <summary>Deny, which has the focus first (rule 4).</summary>
    public Button Deny { get; }

    /// <summary>Approve, enabled only when the request allows it.</summary>
    public Button Approve { get; }

    /// <summary>The answer for the rest of the session, where the request takes one; collapsed otherwise.</summary>
    public Button ForSession { get; }

    /// <summary>Scrolls the request a screen down while something is unread.</summary>
    public Button More { get; }

    /// <summary>The chevron with the sign and the line: opens the whole card and makes it small again.</summary>
    public DisclosureButton Details { get; }

    /// <summary>The small card's one line of what is asked.</summary>
    public TextBlock Line { get; }

    /// <summary>The amber sign, shown exactly when the session read outside content; its tooltip and name say why.</summary>
    public TextBlock Sign { get; }

    /// <summary>The time left in the small row, only in its last minute.</summary>
    public TextBlock SmallTime { get; }

    /// <summary>Copies the full digest (rule 3).</summary>
    public Button Copy { get; }

    /// <summary>What is still to be read, or what Windows Hello said or will ask.</summary>
    public TextBlock ReadHint { get; }

    /// <summary>The time left in the last minute, and at expiry that no approval can be applied (rule 5).</summary>
    public TextBlock Countdown { get; }

    /// <summary>The time left, quiet, in the title row.</summary>
    public TextBlock TimeLeft { get; }

    /// <summary>The live region that says the time at 60 s and 10 s.</summary>
    public TextBlock Announcer { get; }

    /// <summary>Redraws what changes: the line above the answers, Show more, Approve, Deny, the time and the announcement.</summary>
    public void Refresh()
    {
        string hint = Request.ReadHint.Length > 0 ? Request.ReadHint : Request.HelloNote.Length > 0 ? Request.HelloNote : Request.HelloHint;
        Set(ReadHint, hint);
        Set(Countdown, Request.ShowsCountdown && (Card.IsOpen || Request.IsExpired) ? Request.Countdown : string.Empty);
        Set(SmallTime, Request.ShowsCountdown && !Request.IsExpired ? Request.TimeLeft : string.Empty);
        More.Visibility = Request.AllRead || Request.IsSettled || !Card.IsOpen ? Visibility.Collapsed : Visibility.Visible;
        Approve.IsEnabled = Request.CanApprove;
        ForSession.IsEnabled = Request.CanApprove;
        Deny.IsEnabled = Request.CanDeny;
        Set(TimeLeft, Request.TimeLeft);
        if (!string.Equals(Announcer.Text, Request.Announcement, StringComparison.Ordinal))
        {
            Announcer.Text = Request.Announcement;
            AutomationProperties.SetName(Announcer, Request.Announcement);
            FrameworkElementAutomationPeer.FromElement(Announcer)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>Says where the request stands among those waiting, for example "1 of 2"; nothing with one.</summary>
    public void SetPosition(string position)
    {
        if (_place is { } place)
        {
            Set(place, position);
        }
    }

    private static void Set(TextBlock text, string words)
    {
        text.Text = words;
        AutomationProperties.SetName(text, words);
        text.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border Layout(string position)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _opened.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _opened.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var body = new StackPanel { Spacing = 8, Padding = new Thickness(16, 10, 16, 10) };
        ApprovalCardWords.Closed(body, Card, _blocks);
        ApprovalCardWords.Details(_details, Card, Copy);
        body.Children.Add(_details);
        Scroller.Content = body;
        var status = new StackPanel { Padding = new Thickness(16, 0, 16, 0) };
        foreach (TextBlock line in new[] { ReadHint, Countdown, Announcer })
        {
            line.Margin = new Thickness(0, 0, 0, ReferenceEquals(line, Announcer) ? 0 : 6);
            status.Children.Add(line);
        }

        Add(_opened, Title(position), 0);
        Add(_opened, Scroller, 1);
        Add(grid, _opened, 0);
        Add(grid, status, 1);
        Add(grid, Foot(), 2);
        Refresh();
        var sheet = new Border
        {
            Background = Brush("Ag1CardBrush"),
            BorderBrush = Brush("Ag1StrongBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = grid,
            TabFocusNavigation = Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle,
            XYFocusKeyboardNavigation = Microsoft.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Disabled,
        };
        AutomationProperties.SetAutomationId(sheet, "approval.dialog");
        AutomationProperties.SetName(sheet, "AG1 Sharp asks for your approval: " + Card.Title);
        return sheet;
    }

    /// <summary>The title, where the request stands among those waiting, and the time left, quiet.</summary>
    private Grid Title(string position)
    {
        var title = new Grid { Padding = new Thickness(16, 14, 16, 0), ColumnSpacing = 12 };
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock question = ApprovalFields.Text(Card.Title, "Ag1TextUiMedium", "Ag1ForegroundBrush");
        question.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(question, "approval.heading");
        AutomationProperties.SetName(question, Card.Title);
        AutomationProperties.SetHeadingLevel(question, AutomationHeadingLevel.Level1);
        title.Children.Add(question);
        TextBlock place = Caption(position, "approval.position");
        _place = place;
        place.TextWrapping = TextWrapping.NoWrap;
        place.Foreground = Brush("Ag1SubtleForegroundBrush");
        place.Visibility = position.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(place, 1);
        title.Children.Add(place);
        Grid.SetColumn(TimeLeft, 2);
        title.Children.Add(TimeLeft);
        foreach (FrameworkElement part in new FrameworkElement[] { question, place, TimeLeft })
        {
            part.VerticalAlignment = VerticalAlignment.Top;
        }

        return title;
    }

    /// <summary>
    /// The one row, which is the whole small card: the chevron, the sign and the line, taking the width there is; the time in its last
    /// minute; Show more while the opened card has something unread; then Deny, the session's answer and Approve.
    /// </summary>
    private Grid Foot()
    {
        var foot = new Grid { Padding = new Thickness(6, 6, 8, 6), ColumnSpacing = 6 };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int column = 0; column < 5; column++)
        {
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        Add(foot, Details, 0, column: true);
        Add(foot, SmallTime, 1, column: true);
        Add(foot, More, 2, column: true);
        Add(foot, Deny, 3, column: true);
        Add(foot, ForSession, 4, column: true);
        Add(foot, Approve, 5, column: true);
        return foot;
    }

    private static Button Answer(string text, string key, string id, string name, string style, string accelerator)
    {
        var button = new Button { Style = Style(style), Content = text, Height = 28, MinHeight = 0, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(6) };

        // One thin ring in the focus colour, as a focused field shows it: the system's double ring read as two heavy borders (2026-12-13).
        button.FocusVisualPrimaryBrush = Brush("Ag1FocusBrush");
        button.FocusVisualSecondaryBrush = Brush("Ag1TransparentBrush");
        button.FocusVisualPrimaryThickness = new Thickness(1);
        button.FocusVisualSecondaryThickness = new Thickness(0);
        button.FocusVisualMargin = new Thickness(-2);
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        if (key.Length > 0)
        {
            // The key leaves the button's face (2026-12-13) and stays in its tooltip and its automation name and accelerator.
            ToolTipService.SetToolTip(button, key);
            AutomationProperties.SetAcceleratorKey(button, accelerator);
        }

        return button;
    }

    private static TextBlock Caption(string text, string id)
    {
        TextBlock caption = ApprovalFields.Text(text, "Ag1TextCaption", "Ag1MutedForegroundBrush");
        caption.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(caption, id);
        AutomationProperties.SetName(caption, text);
        return caption;
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private static void Add(Grid grid, FrameworkElement element, int at, bool column = false)
    {
        if (column)
        {
            Grid.SetColumn(element, at);
        }
        else
        {
            Grid.SetRow(element, at);
        }

        grid.Children.Add(element);
    }
}
