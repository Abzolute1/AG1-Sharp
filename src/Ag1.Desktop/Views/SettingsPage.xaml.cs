using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop.Views;

/// <summary>
/// Settings has a grouped list at the left with Back and "Search settings", the shown page's
/// title with its actions, and the page's own view, made the first time it is shown (<see cref="SettingsViews"/>). Another view opens it at
/// a named page through the window's navigation (<c>models.local</c>, <c>access</c>, an older name such as <c>models.backends</c>, which
/// brings its group into view); Escape and Back return to the session. The content column is 768 px (980 for a wide page), centred, its
/// width set from the viewport here, never from what the page holds.
/// </summary>
internal sealed partial class SettingsPage : UserControl
{
    /// <summary>The gutter either side of the content column.</summary>
    public const double Gutter = 32;

    /// <summary>The list's width with its words, as the XAML sets it.</summary>
    private const double ListWide = 260;

    /// <summary>The list's width as icons alone: a 40 px row inside its 8 px padding either side.</summary>
    private const double ListNarrow = 56;

    /// <summary>
    /// The narrowest column a page reads in: a row's name and its line beside a 200 px choice. Below it beside the full list (a small
    /// window, or a large interface size, the craft audit of 2026-12-11, where a row's line ran a word a line), the list is icons alone.
    /// </summary>
    private const double ReadableColumn = 480;

    private readonly Dictionary<string, ISettingsTopicView> _views = new(StringComparer.Ordinal);
    private ISettingsTopicView? _current;
    private string _shown = string.Empty;
    private string _query = string.Empty;
    private double _viewport;
    private TextBox? _search;
    private bool _narrow;
    private bool _searchOpen;

    private bool IconsOnly => _narrow && !_searchOpen;

    public SettingsPage()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>What the General and About pages need of the window besides its state.</summary>
    internal SettingsWindowFacts? Facts { get; private set; }

    /// <summary>The width of the list at the left, which the window's caption band leaves clear.</summary>
    internal double ListWidth => NavColumn.Width.Value;

    /// <summary>Raised when the list narrows to its icons or widens again, so the window's caption band follows it.</summary>
    internal event EventHandler? ListWidthChanged;

    /// <summary>Attaches the window's state and wires the frame.</summary>
    internal void Attach(ShellContext context, Presentation.Approvals.IHelloVerifier verifier, bool notificationsAvailable, string buildId)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        Facts = new SettingsWindowFacts(verifier, notificationsAvailable, buildId);
        BackHost.Content = SettingsNav.Back(Back);
#if DEBUG
        SettingsFocusProbe.Start(this, PageList, SingleInstance.DataDirectory());
#endif
        SearchHost.Content = SettingsControls.Search("Search settings", Search, "settings.search", out TextBox box);
        _search = box;
        box.KeyDown += OnSearchKey;
        NavScroll.SizeChanged += (_, _) => RevealSelection();
        PageList.SizeChanged += (_, _) => RevealSelection();
        FindButton.Content = SettingsNav.Icon(SettingsNav.SearchIcon, 16);
        FindButton.Click += (_, _) => Find();
        CloseRail.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            CollapseSearch();
        };
        SettingsLayout.Respond(HeadingRow, PageTitle, TitleActions, 200);

        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_query.Length > 0 && _search is { } search)
            {
                search.Text = string.Empty;
                return;
            }

            if (_searchOpen)
            {
                CollapseSearch();
                FindButton.Focus(FocusState.Keyboard);
                return;
            }

            Back();
        };
        KeyboardAccelerators.Add(escape);
        var find = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        find.Invoked += (_, args) =>
        {
            args.Handled = true;
            Find();
        };
        KeyboardAccelerators.Add(find);
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        SectionScroll.SizeChanged += (_, args) => Lay(args.NewSize.Width);
        Root.SizeChanged += (_, args) => Narrow(args.NewSize.Width < ListWide + (2 * Gutter) + ReadableColumn);
        context.Shell.PropertyChanged += OnShellChanged;
        Presentation.Design.Density density = Theming.LiveAppearance.Current.Density;
        Theming.LiveAppearance.Changed += (_, _) =>
        {
            if (Theming.LiveAppearance.Current.Density != density)
            {
                density = Theming.LiveAppearance.Current.Density;
                Forget();
            }
        };
    }

    /// <summary>
    /// Shows the page <paramref name="page"/> names (an older name's page, with its group brought into view) and reads what it shows again;
    /// the page left lets go of any key typed in it.
    /// </summary>
    internal Task ShowAsync(string page)
    {
        try
        {
            return Show(page, SettingsSection.GroupOf(page));
        }
        catch (Exception failed)
        {
            Faults.Record(failed, "settings " + page);
            throw;
        }
    }

    private async Task Show(string page, string reveal)
    {
        SettingsSection section = SettingsSection.Of(page) ?? SettingsSection.All[0];
        bool moved = !string.Equals(_shown, section.Page, StringComparison.Ordinal);
        _shown = section.Page;
        FillList();
        PageTitle.Text = section.Label;
        RevealSelection();

        ISettingsTopicView view = ViewFor(section.Page);
        if (moved || _current is null)
        {
            // An automation invocation can change pages while focus is still in the
            // outgoing form. Hiding it first lets XAML pick an arbitrary control in
            // the next page and scroll that control into view after the top reset.
            if (_current is { } previous && XamlRoot is { } root
                && FocusManager.GetFocusedElement(root) is DependencyObject focused
                && (FocusTree.IsWithin(focused, previous.View) || FocusTree.IsWithin(focused, TitleActions)))
            {
                Button? selected = SettingsSearch.Rows(PageList).FirstOrDefault(button =>
                    string.Equals(AutomationProperties.GetAutomationId(button), section.AutomationId, StringComparison.Ordinal));
                _ = selected?.Focus(FocusState.Programmatic);
            }

            _current?.Left();
            foreach (ISettingsTopicView made in _views.Values)
            {
                made.View.Visibility = ReferenceEquals(made, view) ? Visibility.Visible : Visibility.Collapsed;
            }

            _current = view;
            TitleActions.Content = view.TitleActions;
            _viewport = 0;
            Lay(SectionScroll.ActualWidth);
            // Finish measuring the replacement content before changing the shared
            // viewport. Otherwise a scroll from the previous form can survive the swap.
            SectionScroll.UpdateLayout();
            SectionScroll.ChangeView(null, 0, null, disableAnimation: true);
            if (reveal.Length == 0 && string.IsNullOrWhiteSpace(_query))
            {
                _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (ReferenceEquals(view, _current) && string.Equals(Context?.Nav.Page, page, StringComparison.Ordinal)
                        && XamlRoot is { } attached && FocusManager.GetFocusedElement(attached) is DependencyObject item && FocusTree.IsWithin(item, PageList))
                    {
                        SectionScroll.UpdateLayout();
                        ContentColumn.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
                        SectionScroll.ChangeView(null, 0, null, disableAnimation: true);
                    }
                });
            }
            MotionMoves.TopicIn(TopicHost);
        }

        ShowConnection();
        await view.ShowAsync(section.Page).ConfigureAwait(true);
        if (reveal.Length > 0 && ReferenceEquals(view, _current) && string.Equals(section.Page, _shown, StringComparison.Ordinal))
        {
            Reveal(reveal);
        }
    }

    /// <summary>The view of <paramref name="page"/>, made and attached the first time.</summary>
    private ISettingsTopicView ViewFor(string page)
    {
        string key = SettingsViews.Key(page);
        if (!_views.TryGetValue(key, out ISettingsTopicView? view))
        {
            view = SettingsViews.Make(key, this);
            if (Context is { } context)
            {
                view.Attach(context);
            }

            view.View.Visibility = Visibility.Collapsed;
            TopicHost.Children.Add(view.View);
            _views[key] = view;
        }

        return view;
    }

    /// <summary>The list: every page, or what the search finds while it holds words.</summary>
    private void FillList()
    {
        // The list is made anew; the row that had the focus (the one just pressed, most often) hands it to its successor, so the focus
        // neither jumps into the page with a ring nobody asked for nor leaves a keyboard user's place in the list.
        (string Id, FocusState State)? focused = XamlRoot is { } root
            && FocusManager.GetFocusedElement(root) is Button { FocusState: not FocusState.Unfocused } had
            && FocusTree.IsWithin(had, PageList)
            ? (AutomationProperties.GetAutomationId(had), had.FocusState)
            : null;
        Fill();
        UpdateRail();
        if (focused is { } was && SettingsSearch.Rows(PageList).FirstOrDefault(button => string.Equals(AutomationProperties.GetAutomationId(button), was.Id, StringComparison.Ordinal)) is { } successor)
        {
            _ = successor.Focus(was.State);
        }
    }

    private void Fill()
    {
        if (_query.Trim().Length > 0)
        {
            SettingsNav.Found(PageList, _query, _shown, Pick, (page, setting) => Faults.Run(() => ShowSettingAsync(page, setting)));
        }
        else
        {
            SettingsNav.Fill(PageList, _shown, Count, Pick);
        }
    }

    private void Find()
    {
        if (_narrow)
        {
            _searchOpen = true;
            UpdateRail();
        }

        _ = _search?.Focus(FocusState.Keyboard);
        _search?.SelectAll();
    }

    private void Pick(string page)
    {
        CollapseSearch();
        Context?.Nav.Show(page);
    }

    private void CollapseSearch()
    {
        if (_searchOpen)
        {
            _searchOpen = false;
            if (_search is { Text.Length: > 0 } field)
            {
                field.Text = string.Empty;
            }

            UpdateRail();
        }
    }

    private void RevealSelection()
    {
        _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_query.Length == 0 && IsLoaded && Visibility == Visibility.Visible && SettingsSection.Of(_shown) is { } page)
            {
                NavScroll.UpdateLayout();
                Button? selected = SettingsSearch.Rows(PageList).FirstOrDefault(row =>
                    string.Equals(AutomationProperties.GetAutomationId(row), page.AutomationId, StringComparison.Ordinal));
                if (selected is not null)
                {
                    SettingsLayout.KeepVisible(NavScroll, selected);
                }
            }
        });
    }

    private void OnSearchKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Down && SettingsSearch.Rows(PageList).FirstOrDefault() is { } first)
        {
            args.Handled = first.Focus(FocusState.Keyboard);
        }
        else if (args.Key == Windows.System.VirtualKey.Enter && SettingsIndex.Find(_query) is [var hit, ..])
        {
            args.Handled = true;
            if (hit.Settings is [var setting, ..] && !string.Equals(hit.Page.Label, _query.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Faults.Run(() => ShowSettingAsync(hit.Page.Page, setting.Name));
            }
            else
            {
                Pick(hit.Page.Page);
            }
        }
    }

    private void Search(string words)
    {
        _query = words;
        FillList();
        if (_query.Length > 0)
        {
            _ = NavScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        else
        {
            RevealSelection();
        }
    }

    /// <summary>Shows <paramref name="page"/> and brings the row of <paramref name="setting"/> into view.</summary>
    private Task ShowSettingAsync(string page, string setting)
    {
        CollapseSearch();
        if (string.Equals(Context?.Nav.Page, page, StringComparison.Ordinal))
        {
            Reveal(setting);
            return Task.CompletedTask;
        }

        Context?.Nav.Show(page);
        return LaterAsync(setting);
    }

    private Task LaterAsync(string setting)
    {
        _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Reveal(setting));
        return Task.CompletedTask;
    }

    /// <summary>Brings the row named <paramref name="name"/>, or the group labelled so, into view near the top of the column.</summary>
    private void Reveal(string name)
    {
        if (_current?.View is not { } view || SettingsSearch.Find(view, name) is not { } found)
        {
            return;
        }

        found.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.1, AnimationDesired = Motion.Enabled });
        if (FocusManager.FindFirstFocusableElement(found) is Control control)
        {
            control.Focus(FocusState.Keyboard);
        }
    }

    /// <summary>A page's count in the list: the library's models for Local models; none for the others.</summary>
    private int? Count(string page) =>
        string.Equals(page, "models.local", StringComparison.Ordinal) && Context?.Shell.Settings?.Page(static (calls, ui) => new LocalModelsViewModel(calls, ui)) is { State: SettingsPageState.Ready or SettingsPageState.Empty } models
            ? models.Count
            : null;

    /// <summary>
    /// Lays the column out for a viewport <paramref name="width"/> wide, from the width alone and never from what the page holds: the
    /// page's column (664 px, or 980 for a wide one) when there is room, what is left inside the gutters otherwise, centred.
    /// </summary>
    private void Lay(double width)
    {
        if (width <= 0 || width == _viewport)
        {
            return;
        }

        _viewport = width;
        bool wide = SettingsSection.Of(_shown) is { Wide: true };
        double gutter = width < 500 ? 16 : Gutter;
        ContentColumn.Width = Math.Max(0, Math.Min(wide ? SettingsSection.WideColumnWidth : SettingsSection.ColumnWidth, width - (2 * gutter)));
    }

    /// <summary>The list as icons alone, or with its words again; the search is put away while it is narrow.</summary>
    private void Narrow(bool narrow)
    {
        if (narrow == _narrow)
        {
            return;
        }

        _narrow = narrow;
        _searchOpen = narrow && _search is { Text.Length: > 0 };
        NavColumn.Width = new GridLength(narrow ? ListNarrow : ListWide);
        UpdateRail();
        RevealSelection();
        ListWidthChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateRail()
    {
        bool compact = IconsOnly;
        Rail.Width = compact ? ListNarrow : ListWide;
        CloseRail.Visibility = _searchOpen ? Visibility.Visible : Visibility.Collapsed;
        SectionScroll.IsHitTestVisible = !_searchOpen;
        Rail.TabFocusNavigation = _searchOpen ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Local;
        SearchHost.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        FindButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        foreach (TextBlock category in PageList.Children.OfType<TextBlock>())
        {
            category.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }

        SettingsNav.Narrow(BackHost.Content is Button back ? [back, .. SettingsSearch.Rows(PageList)] : SettingsSearch.Rows(PageList), compact);
    }

    /// <summary>
    /// A page that reads the Host shows the offline state while the window is not connected: Settings' designed state, with "Connect"
    /// when nothing is connecting already.
    /// </summary>
    private void ShowConnection()
    {
        ConnectionState? state = Context?.Shell.State;
        bool offline = _current is { NeedsHost: true } && state != ConnectionState.Connected;
        Offline.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
        TopicHost.Visibility = offline ? Visibility.Collapsed : Visibility.Visible;
        if (TitleActions.Content is UIElement actions)
        {
            actions.Visibility = offline ? Visibility.Collapsed : Visibility.Visible;
        }

        if (!offline || Context is not { } context)
        {
            Offline.Content = null;
            return;
        }

        bool trying = state is ConnectionState.Connecting or ConnectionState.Reconnecting;
        Offline.Content = SettingsStates.Message(
            SettingsStates.OfflineIcon,
            trying ? "Connecting to the background service" : "Not connected to the background service",
            trying
                ? "These settings live in AG1 Sharp's background service on this PC. They show as soon as it answers."
                : "These settings live in AG1 Sharp's background service on this PC. Nothing you changed is lost.",
            "settings.offline",
            trying ? null : "Connect",
            () => Faults.Run(() => context.Shell.ConnectAsync(startHost: true, CancellationToken.None)),
            "settings.offline.connect");
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (Visibility != Visibility.Visible || _shown.Length == 0)
        {
            return;
        }

        if (string.Equals(args.PropertyName, nameof(ShellViewModel.State), StringComparison.Ordinal))
        {
            ShowConnection();
        }
        else if (string.Equals(args.PropertyName, nameof(ShellViewModel.Settings), StringComparison.Ordinal) && _current is { } current)
        {
            // A connection opened while a page shows: it is read on this one.
            Faults.Run(() => current.ShowAsync(_shown));
        }
    }

    /// <summary>
    /// Lets go of every page's view but the one shown, after the density changed: each is made again in the new density the next time it
    /// is shown, with what it reads again from the Host.
    /// </summary>
    private void Forget()
    {
        foreach ((string key, ISettingsTopicView view) in _views.Where(pair => !ReferenceEquals(pair.Value, _current)).ToList())
        {
            view.Left();
            _ = TopicHost.Children.Remove(view.View);
            _ = _views.Remove(key);
        }
    }

    /// <summary>Refreshes the list's counts, as a page's view learns them.</summary>
    internal void Recount()
    {
        if (string.IsNullOrWhiteSpace(_query) && SettingsSection.Of("models.local") is { } section
            && SettingsSearch.Rows(PageList).FirstOrDefault(row => string.Equals(AutomationProperties.GetAutomationId(row), section.AutomationId, StringComparison.Ordinal)) is { } local)
        {
            SettingsNav.SetCount(local, section, Count(section.Page));
            SettingsNav.Narrow([local], IconsOnly);
        }
    }

    private void Back()
    {
        CollapseSearch();
        _current?.Left();
        Context?.Nav.Show(string.Empty);
    }
}
