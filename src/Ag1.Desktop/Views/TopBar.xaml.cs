using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The top bar (v11): the sidebar's toggle, back and forward over the window's places, the crumb with the session's menu,
/// the state, the session panel's toggle and the caption buttons. It holds no state; what it shows is bound to the context. The
/// session's menu (D19) is made as it opens: the session panel, and what can be done to the session.
/// </summary>
internal sealed partial class TopBar : UserControl
{
    public TopBar()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>The bar itself, which drags the window.</summary>
    internal FrameworkElement DragBar => Bar;

    /// <summary>The session's title, where a menu the keyboard asked for opens.</summary>
    internal FrameworkElement Title => SessionTitle;

    /// <summary>The bar's controls and its caption buttons, through which the pointer must reach the app rather than drag the window.</summary>
    internal IReadOnlyList<FrameworkElement> Interactive => [Leading, StateArea, Captions];

    /// <summary>
    /// Over Settings, which takes the whole window (the v13 boards): only the caption buttons stay, on the page's colour, and the bar starts
    /// right of Settings' list (<paramref name="list"/> px), so the list keeps its own top; the bar comes back whole when Settings is left.
    /// </summary>
    internal void ShowOver(double? list)
    {
        bool over = list is not null;
        Leading.Visibility = over ? Visibility.Collapsed : Visibility.Visible;
        StateArea.Visibility = over ? Visibility.Collapsed : Visibility.Visible;
        Bar.Margin = new Thickness(list ?? 0, 0, 0, 0);
        Bar.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[over ? "Ag1BackgroundBrush" : "Ag1SidebarBrush"];
        Bar.BorderThickness = new Thickness(0, 0, 0, over ? 0 : 1);
    }

    /// <summary>Attaches the window's state and wires the bar's controls to it.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        ToggleSidebar.Click += (_, _) => context.Commands.ToggleSidebar();
        BackButton.Click += (_, _) => context.Nav.Back();
        ForwardButton.Click += (_, _) => context.Nav.Forward();
        TitleMenu.Opening += (_, _) => FillMenu(context);
        MockupsButton.Click += (_, _) => Faults.Run(async () =>
        {
            // The board takes the keyboard once it has opened, so that its keys work at once and the button keeps no focus ring.
            if (context.Shell.SelectedSession is { } session && await context.Shell.Preview.OpenBoardAsync(session.SessionId, CancellationToken.None).ConfigureAwait(true) is null)
            {
                context.Commands.FocusPreview();
            }
        });
        PreviewButton.Click += (_, _) => context.Commands.TogglePreview();
        Bindings.Update();
    }

    private void FillMenu(ShellContext context)
    {
        TitleMenu.Items.Clear();
        if (context.Shell.SelectedSession is not { } session || context.Nav.ShowingPage)
        {
            return;
        }

        var panel = new MenuFlyoutItem { Text = "Show or hide the session panel", KeyboardAcceleratorTextOverride = Shortcuts.Of(Shortcuts.Panel).Keys };
        AutomationProperties.SetAutomationId(panel, "session.panel");
        AutomationProperties.SetName(panel, "Show or hide the session panel");
        AutomationProperties.SetAcceleratorKey(panel, Shortcuts.Of(Shortcuts.Panel).Gesture);
        panel.Click += (_, _) => context.Commands.TogglePanel(animate: true);
        TitleMenu.Items.Add(panel);
        var thinking = new ToggleMenuFlyoutItem { Text = "Show model thinking", IsChecked = !context.Preferences.ThinkingHidden };
        AutomationProperties.SetAutomationId(thinking, "session.thinking");
        AutomationProperties.SetName(thinking, "Show model thinking");
        ToolTipService.SetToolTip(thinking, "Show or hide thinking in all chats, including earlier replies. Model effort stays the same.");
        thinking.Click += (_, _) => context.ShowThinking(thinking.IsChecked);
        TitleMenu.Items.Add(thinking);
        TitleMenu.Items.Add(new MenuFlyoutSeparator());
        SessionActions.Fill(TitleMenu, session, context, "session.", SessionTitle);
    }
}
