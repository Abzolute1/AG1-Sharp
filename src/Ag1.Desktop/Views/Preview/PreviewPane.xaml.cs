using System.ComponentModel;
using System.Globalization;
using Ag1.Desktop.Presentation.Preview;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Preview;

/// <summary>
/// The preview pane (design spec P9.0, plan revision 167): the right side of a session while a page is open, as wide as about half of
/// it. It is the desk's browser: the desk opens, reloads and reads the page through it, on the UI thread; Reload and Close are the user's.
/// The WebView2 inside is made the first time a page is opened, and kept. On a mockup board (P9.0b, plan revision 177) its header carries
/// the board's zoom, Fit and 100%, and a mockup opened at full size offers the way back.
/// </summary>
internal sealed partial class PreviewPane : UserControl, IPreviewBrowser
{
    private const double Share = 0.48;
    private const double Narrowest = 360;
    // Keep chat usable beside a 360 DIP board on a 1024 DIP desktop with the sidebar open.
    private const double ChatMinimum = 400;
    private const double Widest = 1_200;

    /// <summary>The board's colours by role, from the app's own brushes, so that it follows the app's theme.</summary>
    private static readonly (string Role, string Brush)[] BoardColors =
    [
        ("background", "Ag1BackgroundBrush"), ("foreground", "Ag1ForegroundBrush"), ("muted", "Ag1MutedForegroundBrush"),
        ("subtle", "Ag1SubtleForegroundBrush"), ("border", "Ag1BorderBrush"), ("card", "Ag1CardBrush"), ("select", "Ag1LinkBrush"),
        ("use", "Ag1PlanAccentBrush"), ("danger", "Ag1RemovedBrush"),
    ];

    private PreviewDesk? _desk;
    private PreviewWeb? _web;
    private FrameworkElement? _beside;
    private Window? _window;
    private ShellContext? _context;
    private PreviewWidth _widths = PreviewWidth.InMemory();
    private bool _closing;
    private bool _wide;

    public PreviewPane()
    {
        InitializeComponent();
    }

    /// <summary>Attaches the shell's preview desk, and lets it send the pane pages; the browser closes before <paramref name="window"/> does.</summary>
    internal void Attach(ShellContext context, FrameworkElement beside, Window window)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(beside);
        ArgumentNullException.ThrowIfNull(window);
        _desk = context.Shell.Preview;
        _context = context;
        _beside = beside;
        _window = window;
        _widths = PreviewWidth.Load(PreviewWidth.FileIn(SingleInstance.DataDirectory()));
        WideButton.Click += (_, _) => ToggleWide();
        _desk.WideAsked += (_, _) => ToggleWide();
        _desk.ToggleAsked += (_, _) => TogglePreview();
        window.AppWindow.Closing += OnWindowClosing;
        _web = new PreviewWeb(Web, _desk);
        _desk.Page.PropertyChanged += OnPageChanged;
        beside.SizeChanged += (_, _) => Widen();
        ReloadButton.Click += (_, _) => _ = _web.ReloadAsync(CancellationToken.None);
        CloseButton.Click += (_, _) => Hide();
        BackButton.Click += (_, _) => _ = _desk.BackToBoardAsync();
        FitButton.Click += (_, _) => _desk.Command("fit");
        ActualButton.Click += (_, _) => _desk.Command("actual");
        _desk.Theme(Colors(), Dark);
        Strip(_desk.Tabs);
        ActualThemeChanged += (_, _) => Theme();
        Web.CoreWebView2Initialized += (_, _) => Theme();
        _desk.Show(this);
#if DEBUG
        BoardProbe.Start(Web, SingleInstance.DataDirectory());
#endif
    }

    /// <summary>
    /// The strip of tabs in the header's title place (2026-12-13), for two tabs or more; one page alone keeps the plain title. Its titles and
    /// closed tabs are kept in the data directory. A choice opens its page as the owner's, so the keyboard goes into the page.
    /// </summary>
    private void Strip(PreviewTabs tabs)
    {
        tabs.Keep(PreviewTabMemory.Load(PreviewTabMemory.FileIn(SingleInstance.DataDirectory())));
        // The first tab's words start near where the title's do: the tab's own inset takes most of the header's.
        var strip = new PreviewTabStrip { Margin = new Thickness(-6, 0, 0, 0) };
        Grid.SetColumn(strip, 1);
        Header.Children.Add(strip);
        strip.Attach(tabs);
        strip.Chosen = tab => Faults.Run(async () =>
        {
            if (await tabs.OpenAsync(tab, CancellationToken.None).ConfigureAwait(true) is null)
            {
                FocusPage();
            }
        });
        strip.Closing = tab => Faults.Run(() => tabs.CloseAsync(tab, CancellationToken.None));
        void Show()
        {
            strip.Visibility = tabs.HasStrip ? Visibility.Visible : Visibility.Collapsed;
            Heading.Visibility = tabs.HasStrip ? Visibility.Collapsed : Visibility.Visible;
        }

        tabs.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(PreviewTabs.HasStrip), StringComparison.Ordinal))
            {
                Show();
            }
        };
        Show();
    }

    /// <inheritdoc />
    public async Task<string?> LoadAsync(Uri address, CancellationToken cancellationToken)
    {
        Visibility = Visibility.Visible;
        _wide = _widths.IsWide(Workspace());
        Widen();
        // The board is drawn on its own surface from its first frame; a page keeps the browser's white until it says otherwise.
        Web.DefaultBackgroundColor = _desk!.Page.IsBoard ? Surface() : Microsoft.UI.Colors.White;
        Theme();
        return await _web!.LoadAsync(address, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Whether the app is drawn dark: every theme but Light.</summary>
    private bool Dark => ActualTheme != ElementTheme.Light;

    /// <summary>
    /// The app's theme, light or dark, for the board and for every page the pane shows (2026-12-10): a mockup's base stylesheet, and any page
    /// that asks prefers-color-scheme, follows the app rather than Windows. The browser's profile takes it once the browser is made.
    /// </summary>
    private void Theme()
    {
        _desk?.Theme(Colors(), Dark);
        if (Web.CoreWebView2 is { } core)
        {
            core.Profile.PreferredColorScheme = Dark ? Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Dark : Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Light;
        }
    }

    /// <inheritdoc />
    public Task<string?> ReloadAsync(CancellationToken cancellationToken) => _web!.ReloadAsync(cancellationToken);

    /// <inheritdoc />
    public Task<string> EvaluateAsync(string expression, CancellationToken cancellationToken) => _web!.EvaluateAsync(expression, cancellationToken);

    /// <inheritdoc />
    public Task<string?> EvaluateInFrameAsync(string expression, Func<string, bool> matches, CancellationToken cancellationToken) =>
        _web!.EvaluateInFrameAsync(expression, matches, cancellationToken);

    /// <inheritdoc />
    public void Post(string json) => _web?.Post(json);

    /// <inheritdoc />
    public void Unload() => _web?.Clear();

    /// <inheritdoc />
    public Task<string> DevToolsAsync(string method, string parameters, CancellationToken cancellationToken) => _web!.DevToolsAsync(method, parameters, cancellationToken);

    /// <summary>
    /// The board's surface as its page draws it (board.css, <c>--surface</c>): a tenth of the way from the app's background to its text, so
    /// that the pane shows no other colour before the page's first frame.
    /// </summary>
    private static Windows.UI.Color Surface()
    {
        Windows.UI.Color background = Brush("Ag1BackgroundBrush") ?? Microsoft.UI.Colors.White;
        Windows.UI.Color text = Brush("Ag1ForegroundBrush") ?? background;
        static byte Mix(byte from, byte to) => (byte)Math.Round((from * 0.9) + (to * 0.1), MidpointRounding.AwayFromZero);
        return Windows.UI.Color.FromArgb(255, Mix(background.R, text.R), Mix(background.G, text.G), Mix(background.B, text.B));

        static Windows.UI.Color? Brush(string key) =>
            Application.Current.Resources.TryGetValue(key, out object? found) && found is SolidColorBrush solid ? solid.Color : null;
    }

    /// <summary>The app's colours by role, each <c>#rrggbb</c>, for the board.</summary>
    private static Dictionary<string, string> Colors()
    {
        var colors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string role, string brush) in BoardColors)
        {
            if (Application.Current.Resources.TryGetValue(brush, out object? found) && found is SolidColorBrush solid)
            {
                colors[role] = string.Create(CultureInfo.InvariantCulture, $"#{solid.Color.R:x2}{solid.Color.G:x2}{solid.Color.B:x2}");
            }
        }

        return colors;
    }

    /// <summary>The window is closing: the browser ends first, so that none of its processes outlives the app.</summary>
    private async void OnWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_closing || _web is not { Started: true } web)
        {
            return;
        }

        args.Cancel = true;
        _closing = true;
        _desk?.Closed();
        await web.CloseAsync().ConfigureAwait(true);
        _window!.Close();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs args)
    {
        PreviewPage page = _desk!.Page;
        switch (args.PropertyName)
        {
            case nameof(PreviewPage.IsOpen):
                Visibility = page.IsOpen ? Visibility.Visible : Visibility.Collapsed;
                Widen();
                break;
            case nameof(PreviewPage.Heading):
                Heading.Text = page.Heading;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Heading, page.Heading);
                break;
            case nameof(PreviewPage.Notice):
                NoticeLine.Text = page.Notice ?? string.Empty;
                NoticeLine.Visibility = page.Notice is null ? Visibility.Collapsed : Visibility.Visible;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(NoticeLine, page.Notice ?? string.Empty);
                break;
            case nameof(PreviewPage.IsBoard):
                BoardControls.Visibility = page.IsBoard ? Visibility.Visible : Visibility.Collapsed;
                break;
            case nameof(PreviewPage.CanGoBack):
                BackButton.Visibility = page.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
                break;
            case nameof(PreviewPage.Zoom):
                ZoomText.Text = page.Zoom;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(ActualButton, "Now " + page.Zoom);
                break;
        }
    }

    /// <summary>
    /// Gives the preview the whole of the session's width, over the chat, or gives the chat back (P9.0b, plan revision 179). The chat is
    /// only covered, never changed, so it comes back exactly as it was; the choice is kept for the workspace, and a board is fitted again.
    /// </summary>
    internal void ToggleWide()
    {
        if (_desk is not { Page.IsOpen: true } desk)
        {
            return;
        }

        if (NeedsFullWidth)
        {
            // The preview already covers the session. Give the chat back without changing
            // the workspace's split preference for the next time the window has room.
            Hide();
            return;
        }

        _wide = !_wide;
        _widths.Set(Workspace(), _wide);
        Widen();
        if (desk.Page.IsBoard)
        {
            // Everything, whatever is selected: the header's Fit would fit the selected frame alone.
            desk.Command("fitAll");
        }

        _ = Web.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// The top bar's "Preview" or Ctrl+Shift+P (row D-P8-117): hides the pane while it shows the page of the chat on screen, else shows
    /// that chat's last page again, as it was, with the keyboard in it.
    /// </summary>
    internal void TogglePreview()
    {
        if (_desk is not { } desk)
        {
            return;
        }

        if (desk.PreviewShown)
        {
            Hide();
            return;
        }

        if (!desk.HasPreview)
        {
            return;
        }

        Faults.Run(async () =>
        {
            if (await desk.ShowAgainAsync(CancellationToken.None).ConfigureAwait(true) is null)
            {
                FocusPage();
            }
        });
    }

    /// <summary>Hides the pane: the page is let go, and the top bar's "Preview" shows it again.</summary>
    private void Hide()
    {
        _desk?.Closed();
        _web?.Clear();
    }

    /// <summary>Puts the keyboard focus in the page the pane shows; nothing when none is shown.</summary>
    internal void FocusPage()
    {
        if (Visibility == Visibility.Visible)
        {
            _ = Web.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>The workspace of the chat whose page the pane shows; null when the shell does not know it.</summary>
    private string? Workspace() =>
        _context?.Shell.Sessions.FirstOrDefault(session => string.Equals(session.SessionId, _desk?.Page.SessionId, StringComparison.Ordinal))?.WorkspaceId;

    // A narrow window shows the file on its own. This is temporary, so resizing
    // the window never changes the width preference saved for this workspace.
    private bool NeedsFullWidth => _beside is { ActualWidth: > 0 and < (Narrowest + ChatMinimum) };

    private void Widen()
    {
        bool full = _wide || NeedsFullWidth;
        Grid.SetColumn(this, full ? 0 : 2);
        Grid.SetColumnSpan(this, full ? 3 : 1);
        Canvas.SetZIndex(this, full ? 2 : 0);
        WideButton.Visibility = NeedsFullWidth ? Visibility.Collapsed : Visibility.Visible;
        WideIcon.Visibility = _wide ? Visibility.Collapsed : Visibility.Visible;
        NarrowIcon.Visibility = _wide ? Visibility.Visible : Visibility.Collapsed;
        string name = _wide ? "Give the chat back" : "Use the whole window";
        ToolTipService.SetToolTip(WideButton, name + " (Ctrl+Shift+E)");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(WideButton, name);
        if (full)
        {
            Width = double.NaN;
        }
        else if (_beside is { ActualWidth: > 0 } beside)
        {
            Width = Math.Clamp(beside.ActualWidth * Share, Narrowest, Math.Min(Widest, beside.ActualWidth - ChatMinimum));
        }
    }
}
