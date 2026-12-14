using System.ComponentModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Theming;
using Ag1.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop;

/// <summary>
/// The shell's window (contract 3; v11). It composes the views under <c>Views/</c>, hands each the shared
/// <see cref="ShellContext"/>, and does what spans them: where the window is (pages made the first time they are shown), the
/// session panel, the sidebar's folding, the keyboard's window-wide keys, the theme and the window's place on screen. It owns
/// the view model and ends its connection when the window closes.
/// </summary>
internal sealed partial class MainWindow : Window, IShellCommands, IDisposable
{
    private readonly DisplayPreferences _preferences;
    private readonly ThemeApplier _theme;
    private readonly AppearanceApplier _appearance;
    private readonly SessionPanel _details;
    private readonly FollowRule _follow;
    private readonly WindowPlacement _placement;
    private readonly Approvals.WindowsHelloVerifier _hello;
    private readonly Approvals.ApprovalPresenter _approvals;
    private readonly Dictionary<string, FrameworkElement> _pages = new(StringComparer.Ordinal);
    private readonly PaletteHost _palette;
    private readonly string _buildId;
    private readonly ChatStartPresenter _start;
    private bool _choosing;
    private bool _watchingModels;

    internal MainWindow(IHostConnector connector, IUiDispatcher ui, string buildId, DisplayPreferences preferences)
    {
        Shell = new ShellViewModel(connector, ui, buildId);
        _buildId = buildId;
        Nav = new Navigation(Shell);
        _preferences = preferences;

        // A new reasoning block starts folded or not as the owner last left one (row D-P8-117), and, while it arrives, with the window of
        // its newest lines or only its newest line (row D-P8-123), kept with the other view choices.
        Shell.Thoughts.Open = preferences.ThinkingOpen;
        Shell.Thoughts.Window = preferences.ThinkingWindow;
        Shell.Thoughts.PropertyChanged += (_, _) => (preferences.ThinkingOpen, preferences.ThinkingWindow) = (Shell.Thoughts.Open, Shell.Thoughts.Window);

        // Whether the local model server outlives the desktop (Settings, Models, Local models), known before the composer is made and takes
        // back a server an earlier run kept.
        Hosting.LocalModelServer.Follow(preferences);
        InitializeComponent();
        _start = new ChatStartPresenter(Shell, Nav, preferences, StartScreen, ui, Composer.Composer);
        Context = new ShellContext(Shell, Nav, preferences, new Presentation.TaskPane.SessionOverview(), this) { Start = _start };
        _placement = WindowPlacement.Apply(this, preferences);
        _theme = new ThemeApplier(Application.Current.Resources, Root, preferences.Theme);
        WindowChrome.Apply(this, TopBar, () => Sidebar.Settle());

        // The approval dialog and the Settings page ask the same Windows Hello.
        _hello = new Approvals.WindowsHelloVerifier(Handle);
        Shell.Approvals.Verifier = _hello;

        TopBar.Attach(Context);
        JournalBanner.Attach(Context);
        Sidebar.Attach(Context);
        Start.Attach(Context);
        Conversation.Attach(Context);
        _follow = new FollowRule(Conversation.ConversationScroll, Conversation.ConversationColumn, Conversation.JumpToLatest);
        Shell.PropertyChanged += (_, args) =>
        {
            // Another session's transcript opens at its end, following (v11 stage B).
            if (string.Equals(args.PropertyName, nameof(ShellViewModel.Conversation), StringComparison.Ordinal))
            {
                _follow.Resume();
            }
        };
        Composer.Attach(Context, _follow.Resume);
        Composer.Todos.Attach(Context, Composer.PlanBar);
        Speed.Attach(Context, Composer.Column);
        _appearance = new AppearanceApplier(preferences, Scaler, Conversation.ConversationColumn, Composer.Column, Root);
        Panel.Attach(Context);
        PreviewPane.Attach(Context, SessionView, this);
        // What the owner does on a board goes into the message, and a mockup's Save to a file (plan revision 177; 2026-12-10).
        Views.BoardComposer.Follow(Shell.Preview, Composer, () => Handle);
        FirstRunScreen.Attach(Context);
        _details = new SessionPanel(
            new PanelParts(Panel, TopBar.DetailsToggle, Panel.Grip, SessionView, Panel.ChangesSection, Panel.ChangesList),
            Context.Overview,
            preferences,
            () => Root.ActualWidth,
            () => Faults.Run(() => Shell.TaskPane?.Journal.LoadAsync(CancellationToken.None) ?? Task.CompletedTask));
        _details.Watch(Shell);

        Nav.PropertyChanged += OnNavigated;
        Split.IsPaneOpen = preferences.SidebarOpen;
        Root.SizeChanged += (_, args) => Fold(args.NewSize.Width < Scales.FoldSidebarBelow);
        _palette = new PaletteHost(Root, Context, () => Composer.PickerLabels);
        ShellKeys.Attach(Root, Keys());
        ReconnectView.Keep(Shell, Conversation.ConversationScroll, _follow);
        _approvals = new Approvals.ApprovalPresenter(Shell.Approvals, this, ApprovalLayer, Main, () => SessionView.Visibility == Visibility.Visible ? Composer.Card : null, () => Conversation.ConversationScroll);
        Closed += (_, _) => Dispose();
    }

    /// <summary>The shell's view model.</summary>
    internal ShellViewModel Shell { get; }

    /// <summary>Where the window is, and where it was.</summary>
    internal Navigation Nav { get; }

    /// <summary>What every view shares.</summary>
    internal ShellContext Context { get; }

    /// <summary>Whether this PC can show the app's notifications; the tray's integration says so once it has started (C37).</summary>
    internal bool NotificationsAvailable { get; set; } = true;

    /// <inheritdoc />
    public nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    /// <summary>
    /// The first screen (2026-12-03): with no model at all, the calm screen of two choices; with a model, the start (2026-12-12), whose
    /// first send makes the chat. Decided again whenever the models change while the choices show, so that adding a key or a local model
    /// leads to the start.
    /// </summary>
    public async Task FirstRunAsync()
    {
        HostSetupBody? setup = await Shell.SetupAsync(CancellationToken.None).ConfigureAwait(true);
        FirstRunStep step = FirstRun.Of(setup, Shell.Sessions.Count);
        _choosing = step == FirstRunStep.Choices;
        ShowFirstRun();
        _start.Use(setup, Shell.Sessions.Count);

        if (_choosing && !_watchingModels && Shell.ModelsPage is { } models)
        {
            _watchingModels = true;
            models.Profiles.CollectionChanged += (_, _) =>
            {
                if (_choosing)
                {
                    Faults.Run(FirstRunAsync);
                }
            };
        }
    }

    /// <summary>The choices show while they are wanted and no page is open over them.</summary>
    private void ShowFirstRun()
    {
        if (_choosing && Nav.Page.Length == 0)
        {
            FirstRunScreen.Show();
        }
        else
        {
            FirstRunScreen.Hide();
        }
    }

#if DEBUG
    /// <summary>Starts the debug build's scroll recorder for an unseen window's test (<see cref="ScrollProbe"/>).</summary>
    internal void StartScrollProbe(string dataDirectory) =>
        ScrollProbe.Start(Conversation.ConversationScroll, Conversation.Repeater, _follow, dataDirectory, unseen: true);

#endif
    /// <summary>Starts the local model server when the local profile is in use and its server does not answer (plan revision 139).</summary>
    public Task EnsureLocalModelAsync() => Composer.EnsureLocalModelAsync();

    public void Dispose()
    {
        _placement.Keep();
        Composer.Dispose();
        _theme.Dispose();
        Nav.PropertyChanged -= OnNavigated;
        _ = Shell.DisposeAsync().AsTask();
    }

    /// <inheritdoc />
    public void OpenRecord(string view)
    {
        if (PageFor("record") is RecordPage record)
        {
            record.Open(view);
        }
    }

    /// <inheritdoc />
    public void TogglePanel(bool animate) => _details.Toggle(animate);

    /// <inheritdoc />
    public void ToggleSidebar()
    {
        Split.IsPaneOpen = !Split.IsPaneOpen;
        if (Split.DisplayMode == SplitViewDisplayMode.Inline)
        {
            _preferences.SidebarOpen = Split.IsPaneOpen;
        }
    }

    /// <inheritdoc />
    public void ChooseTheme(ThemeChoice choice)
    {
        _preferences.Theme = choice;
        _theme.Choose(choice);
    }

    /// <inheritdoc />
    public void FocusComposer() => Composer.Composer.Focus(FocusState.Programmatic);

    /// <inheritdoc />
    public void FocusPreview() => PreviewPane.FocusPage();

    /// <inheritdoc />
    public void TogglePreview() => PreviewPane.TogglePreview();

    /// <inheritdoc />
    public void CloseOverlays()
    {
        if (_details.CloseIfOver())
        {
            return;
        }

        if (Split.DisplayMode == SplitViewDisplayMode.Overlay && Split.IsPaneOpen)
        {
            Split.IsPaneOpen = false;
        }
    }

    /// <inheritdoc />
    public Task NewSessionAsync(FrameworkElement anchor) => NewSessions.StartAsync(Context);

    /// <inheritdoc />
    public FrameworkElement Anchor => TopBar.Title;

    /// <inheritdoc />
    public void OpenPalette() => _palette.Toggle();

    /// <inheritdoc />
    public void OpenModelMenu()
    {
        if (SessionView.Visibility == Visibility.Visible)
        {
            Composer.OpenModelMenu();
        }
    }

    /// <inheritdoc />
    public void OpenAccessMenu()
    {
        if (SessionView.Visibility == Visibility.Visible)
        {
            Composer.OpenAccessMenu();
        }
    }

    /// <inheritdoc />
    public void ShowKeyboardShortcuts()
    {
        Nav.Show("keyboard");
    }

    /// <inheritdoc />
    public void RevealChange(string path) => Conversation.RevealChange(path);

    /// <inheritdoc />
    public void ConfirmClose(SessionItem session) => SessionActions.Confirm(session, Context, TopBar.Title);

    /// <summary>Shows the page <see cref="Nav"/> is on: made the first time, read again from the Host each time (C30).</summary>
    private void OnNavigated(object? sender, PropertyChangedEventArgs args)
    {
        if (!string.Equals(args.PropertyName, nameof(Navigation.Page), StringComparison.Ordinal))
        {
            return;
        }

        string page = Nav.Page;
        ShowFirstRun();
        FrameworkElement? shown = page.Length == 0 ? null : PageFor(page);
        foreach (FrameworkElement made in _pages.Values)
        {
            made.Visibility = ReferenceEquals(made, shown) ? Visibility.Visible : Visibility.Collapsed;
        }

        PageScroll.Visibility = shown is not null and not RecordPage and not SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        RecordHost.Visibility = shown is RecordPage ? Visibility.Visible : Visibility.Collapsed;

        // Settings takes the whole window (the v13 boards): its list in place of the sessions, no top bar but the caption buttons over its
        // content; the session comes back as it was when it is left.
        SettingsHost.Visibility = shown is SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        TopBar.ShowOver(shown is SettingsPage settingsShown ? settingsShown.ListWidth : null);

        Start.Visibility = page.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ChangeView(horizontalOffset: null, verticalOffset: 0, zoomFactor: null, disableAnimation: true);
        Task reading = shown is SettingsPage settings ? settings.ShowAsync(page) : Task.CompletedTask;
        Faults.Run(() => reading);
    }

    /// <summary>The view of <paramref name="page"/>, made and attached the first time it is asked for, then kept.</summary>
    private FrameworkElement? PageFor(string page)
    {
        // Every section of Settings is one page (v11, stage D).
        if (SettingsSection.Of(page) is not null)
        {
            page = "settings";
        }

        if (_pages.TryGetValue(page, out FrameworkElement? made))
        {
            return made;
        }

        FrameworkElement? view = page switch
        {
            "settings" => Made(new SettingsPage(), static (view, window) =>
            {
                view.Attach(window.Context, window._hello, window.NotificationsAvailable, window._buildId);
                view.ListWidthChanged += (_, _) => window.TopBar.ShowOver(view.Visibility == Visibility.Visible ? view.ListWidth : null);
            }),
            "record" => Made(new RecordPage(), static (view, window) => view.Attach(window.Context)),
            _ => null,
        };
        if (view is null)
        {
            return null;
        }

        (view switch { SettingsPage => SettingsHost, RecordPage => RecordHost, _ => PageHost }).Children.Add(view);
        _pages[page] = view;
        return view;
    }

    private T Made<T>(T view, Action<T, MainWindow> attach)
        where T : FrameworkElement
    {
        attach(view, this);
        return view;
    }
    /// <summary>
    /// What each of the window's shortcuts does (<see cref="Shortcuts"/>); <see cref="ShellKeys"/> decides when one may. While the
    /// approval sheet is open none acts: it is modal for the app (v11, stage D).
    /// </summary>
    private Dictionary<string, Action> Keys() => KeysOf(new(StringComparer.Ordinal)
    {
        [Shortcuts.Regions] = NextRegion,
        [Shortcuts.Close] = CloseOverlays,
        [Shortcuts.NewSession] = () => Faults.Run(() => NewSessionAsync(TopBar.Title)),
        [Shortcuts.Palette] = OpenPalette,
        [Shortcuts.Sidebar] = ToggleSidebar,
        [Shortcuts.Panel] = () => _details.Toggle(animate: false),
        [Shortcuts.PanelAlias] = () => _details.Toggle(animate: false),
        [Shortcuts.Preview] = PreviewPane.TogglePreview,
        [Shortcuts.PreviewWide] = PreviewPane.ToggleWide,
        [Shortcuts.Settings] = () => Nav.Show("settings"),
        [Shortcuts.FocusComposer] = FocusComposer,
        [Shortcuts.Back] = Nav.Back,
        [Shortcuts.Forward] = Nav.Forward,
        [Shortcuts.PreviousSession] = () => Step(-1),
        [Shortcuts.NextSession] = () => Step(1),
    });

    private Dictionary<string, Action> KeysOf(Dictionary<string, Action> actions) =>
        actions.ToDictionary(static pair => pair.Key, pair => (Action)(() =>
        {
            if (_approvals?.IsOpen != true)
            {
                pair.Value();
            }
        }), StringComparer.Ordinal);

    /// <summary>Opens the session before or after the one open, in the sidebar's order.</summary>
    private void Step(int step)
    {
        if (Shell.Groups.Beside(Shell.SelectedSession?.SessionId, step) is { } row)
        {
            Nav.Open(row.Item);
        }
    }

    private static bool IsWithin(DependencyObject element, DependencyObject ancestor)
    {
        for (DependencyObject? current = element; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>F6 and Shift+F6 move between the sidebar and the main region (batch C6); with two regions both go across.</summary>
    private void NextRegion()
    {
        bool inSidebar = FocusManager.GetFocusedElement(Root.XamlRoot) is DependencyObject focused && IsWithin(focused, Sidebar);
        if (!inSidebar && Split.DisplayMode == SplitViewDisplayMode.Overlay)
        {
            Split.IsPaneOpen = true;
        }

        DependencyObject region = inSidebar ? Main : Sidebar;
        if (FocusManager.FindFirstFocusableElement(region) is Control first)
        {
            first.Focus(FocusState.Keyboard);
        }
    }

    /// <summary>Folds the sidebar behind the top bar's toggle in a narrow window, and unfolds it in a wide one (C5).</summary>
    private void Fold(bool narrow)
    {
        _details.Fold(narrow);
        SplitViewDisplayMode mode = narrow ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        if (Split.DisplayMode == mode)
        {
            return;
        }

        Split.DisplayMode = mode;
        Split.IsPaneOpen = !narrow && _preferences.SidebarOpen;
        AutomationProperties.SetName(TopBar.ToggleSidebar, "Show or hide the sessions");
    }
}
