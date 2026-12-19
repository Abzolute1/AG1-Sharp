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

    private readonly SettingsRail _navigation;
    private readonly Dictionary<string, ISettingsTopicView> _views = new(StringComparer.Ordinal);
    private ISettingsTopicView? _current;
    private string _shown = string.Empty;
    private double _viewport;

    internal string Shown => _shown;

    public SettingsPage()
    {
        InitializeComponent();
        _navigation = new SettingsRail(this);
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
        _navigation.Attach();
#if DEBUG
        SettingsFocusProbe.Start(this, PageList, SingleInstance.DataDirectory());
#endif
        SettingsLayout.Respond(HeadingRow, PageTitle, TitleActions, 200);
        SectionScroll.SizeChanged += (_, args) => Lay(args.NewSize.Width);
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
        _navigation.FillList();
        PageTitle.Text = section.Label;
        _navigation.RevealSelection();

        ISettingsTopicView view = ViewFor(section.Page);
        if (moved || _current is null)
        {
            if (_current is null && reveal.Length == 0)
            {
                _navigation.FocusNavigation();
            }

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
            if (reveal.Length == 0 && !_navigation.Searching)
            {
                _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (ReferenceEquals(view, _current) && string.Equals(Context?.Nav.Page, page, StringComparison.Ordinal)
                        && XamlRoot is { } attached && FocusManager.GetFocusedElement(attached) is DependencyObject item && FocusTree.IsWithin(item, PageList))
                    {
                        SectionScroll.UpdateLayout();
                        // A bring-into-view request would target the content below the top margin
                        // and compete with the scroll viewer's own return to the top.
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
    /// <summary>Shows <paramref name="page"/> and brings the row of <paramref name="setting"/> into view.</summary>
    internal Task ShowSettingAsync(string page, string setting)
    {
        _navigation.CollapseSearch();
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

    /// <summary>
    /// Lays the column out for a viewport <paramref name="width"/> wide, from the width alone and never from what the page holds: the
    /// page's column (768 px, or 980 for a wide one) when there is room, what is left inside the gutters otherwise, centred.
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

    internal void Recount() => _navigation.Recount();

    internal void ListWidthUpdated() => ListWidthChanged?.Invoke(this, EventArgs.Empty);

    internal void Back()
    {
        _navigation.CollapseSearch();
        _current?.Left();
        Context?.Nav.Show(string.Empty);
    }
}
