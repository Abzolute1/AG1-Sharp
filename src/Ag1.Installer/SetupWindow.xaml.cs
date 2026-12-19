using System.ComponentModel;
using System.Globalization;
using Ag1.Cli.Setup;
using Ag1.Installer.Views;
using Ag1.Setup;
using Ag1.Setup.Art;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;

namespace Ag1.Installer;

/// <summary>
/// The setup window: 920 by 600, not resizable, its content drawn into the title bar with Windows' own caption buttons in the theme's
/// colours. It shows the model's page and keeps it current: the welcome's facts, the steps as they happen, and how it ended. Escape
/// cancels or closes, the page's main button has the focus (Enter or Space presses it), Tab moves between the buttons with the system's focus ring. Closing the
/// window during an install asks it to stop, as Cancel does.
/// </summary>
internal sealed partial class SetupWindow : Window
{
    private const double WindowWidth = 920;
    private const double WindowHeight = 600;

    private readonly SetupWindowModel _model;
    private readonly SetupSandbox? _sandbox;
    private readonly List<(StepRow Row, Grid Line, StepMark Mark, TextBlock Title, TextBlock Detail)> _rows = [];
    private readonly Microsoft.UI.Xaml.Shapes.Rectangle _copyFill = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid _copyTrack = new() { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3), Visibility = Visibility.Collapsed };

    public SetupWindow(SetupWindowModel model, ArtKind art, SetupSandbox? sandbox)
    {
        _model = model;
        _sandbox = sandbox;
        InitializeComponent();

        if (sandbox?.Theme is { } theme)
        {
            Scaler.RequestedTheme = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase) ? ElementTheme.Light : ElementTheme.Dark;
        }

        // In a sandbox the scale asked for is the whole scale, the display's own included: on a 125 % display, 1.5 is drawn 1.2 over it.
        double real = WindowDpi.ScaleOf(WinRT.Interop.WindowNative.GetWindowHandle(this));
        double factor = sandbox is null ? 1 : sandbox.Scale / real;
        Scaler.Factor = factor;
        Art.ExtraScale = factor;
        Art.Kind = art;
        StepMark.Motion = sandbox is null;
        FolderPath.TextStyle = (Style)Application.Current.Resources["SetupCode"];
        LeadPath.TextStyle = (Style)Application.Current.Resources["SetupLead"];
        ReasonScroll.ViewChanged += (_, _) => ShowReasonBar();
        ReasonScroll.SizeChanged += (_, _) => ShowReasonBar();
        ReasonText.SizeChanged += (_, _) => ShowReasonBar();
        ReasonBar.SizeChanged += (_, _) => ShowReasonBar();

        if (sandbox is not null)
        {
            // The rig's check that nothing is cut off reads this; outside a sandbox nothing is written.
            string report = Path.Combine(sandbox.Root, "layout.txt");
            string? last = null;
            Root.LayoutUpdated += (_, _) => LayoutReport.Keep(Root, Body, report, Dragging, ref last);
        }

        Root.SizeChanged += (_, args) => Fit(args.NewSize);
        Chrome(factor);
        BuildSteps();
        Fill();
        _model.PropertyChanged += OnModelChanged;
        PrimaryButton.Click += async (_, _) => await PrimaryAsync().ConfigureAwait(true);
        CancelButton.Click += (_, _) => Dismiss();
        CloseButton.Click += (_, _) => Close();
        WindowCloseButton.Click += (_, _) =>
        {
            // As the window's close did: during an install it asks the install to stop, as Cancel does.
            if (_model.Page == SetupPage.Installing)
            {
                Dismiss();
                return;
            }

            Close();
        };
        GuideButton.Click += (_, _) => Open(Path.Combine(_model.Facts.Layout.InstallDirectory, AppStarter.GuideFile));
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            Dismiss();
        };
        Root.KeyboardAccelerators.Add(escape);

        // Escape is said in the note and the buttons; WinUI's own key tip for it would float outside the window.
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Root.Loaded += (_, _) => FocusMain();
    }

    /// <summary>The window's frame: AG1's icon, its size at the display's scale, centred, not resizable, the content in the title bar.</summary>
    private void Chrome(double factor)
    {
        AppWindow window = AppWindow;
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icon))
        {
            window.SetIcon(icon);
        }

        window.Title = "AG1 Sharp Setup";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragBar);
        window.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        var presenter = OverlappedPresenter.Create();
        // The sandbox also measures a full-size window on a small test display.
        if (_sandbox is not null)
        {
            (presenter.PreferredMaximumWidth, presenter.PreferredMaximumHeight) = (2048, 1400);
        }

        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;

        // No title bar of Windows' own (the border and its shadow stay): the close button is the window's, drawn at its scale.
        presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        window.SetPresenter(presenter);

        // The client area is the window's size in device pixels at the display's own scale (per monitor, from GetDpiForWindow), so the
        // invisible resize borders Windows adds outside it do not take from the content.
        double scale = WindowDpi.ScaleOf(WinRT.Interop.WindowNative.GetWindowHandle(this)) * factor;
        // On a display too small for it (a 1366 by 768 one at 125 %), the window takes the work area and its body scrolls.
        RectInt32 work = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        window.ResizeClient(new SizeInt32(Math.Min((int)Math.Round(WindowWidth * scale), work.Width - 16), Math.Min((int)Math.Round(WindowHeight * scale), work.Height - 16)));
        window.Move(new PointInt32(work.X + ((work.Width - window.Size.Width) / 2), work.Y + ((work.Height - window.Size.Height) / 2)));
        window.Closing += (_, args) =>
        {
            if (_model.Page == SetupPage.Installing)
            {
                args.Cancel = true;
                Dismiss();
            }
        };

    }

    private void BuildSteps()
    {
        foreach (StepRow row in _model.Steps)
        {
            var mark = new StepMark { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Style = (Style)Application.Current.Resources["SetupText"], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Text = row.Title };
            var detail = new TextBlock { Style = (Style)Application.Current.Resources["SetupMeta"], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 220 };
            var line = new Grid { Height = 32, ColumnSpacing = 12 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(title, 1);
            Grid.SetColumn(detail, 2);
            line.Children.Add(mark);
            line.Children.Add(title);
            line.Children.Add(detail);
            if (row.Step == SetupStep.CopyFiles)
            {
                // A hairline under the copy, as long as the share of files copied: the real count, nothing invented.
                _copyTrack.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle { Fill = (Brush)Palette.Of(Root, "SetupFaintBorderBrush") });
                _copyFill.Fill = (Brush)Palette.Of(Root, "SetupMutedBrush");
                _copyTrack.Children.Add(_copyFill);
                _copyTrack.SizeChanged += (_, _) => CopyShare = _model.CopiedShare;
                Grid.SetColumn(_copyTrack, 1);
                Grid.SetColumnSpan(_copyTrack, 2);
                line.Children.Add(_copyTrack);
            }

            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(title, "setup.step." + row.Step);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(detail, "setup.step." + row.Step + ".detail");
            StepsPanel.Children.Add(line);
            _rows.Add((row, line, mark, title, detail));
            row.PropertyChanged += (_, _) => ShowRow(row);
            ShowRow(row);
        }
    }

    private void ShowRow(StepRow row)
    {
        (StepRow _, Grid _, StepMark mark, TextBlock title, TextBlock detail) = _rows.Single(entry => ReferenceEquals(entry.Row, row));
        mark.Show(row.State);
        if (row.Step == SetupStep.CopyFiles)
        {
            _copyTrack.Visibility = Shown(row.State == StepState.Running);
        }
        title.Foreground = (Brush)Palette.Of(Root, row.State is StepState.Waiting or StepState.Skipped ? "SetupSubtleBrush" : "SetupForegroundBrush");
        detail.Text = row.Detail;
        string state = row.State switch
        {
            StepState.Running => "under way",
            StepState.Done => "done",
            StepState.Unchanged => "nothing to change",
            StepState.Failed => "failed",
            StepState.Skipped => "not done",
            StepState.Removed => "undone",
            _ => "waiting",
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(title, $"{row.Title}, {state}");
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(SetupWindowModel.CopiedShare), StringComparison.Ordinal))
        {
            CopyShare = _model.CopiedShare;
            return;
        }

        Fill();
    }

    /// <summary>Shows the model's page: its heading, its content and its buttons.</summary>
    private void Fill()
    {
        SetupFacts facts = _model.Facts;
        SetupPage page = _model.Page;
        StartPage(page);
        Heading.Text = _model.Heading;
        Lead.Text = LeadOf(page);
        WelcomePanel.Visibility = Shown(page == SetupPage.Welcome);
        StepsPanel.Visibility = Shown(page is SetupPage.Installing or SetupPage.Done);
        EndPanel.Visibility = Shown(page is SetupPage.Failed or SetupPage.Cancelled);

        VersionText.Text = string.Create(CultureInfo.InvariantCulture, $"{facts.Version}  ·  {facts.Files} files  ·  {SetupFacts.Size(facts.Bytes)}");
        FolderPath.Path = facts.Layout.InstallDirectory;
        LeadPath.Path = facts.Layout.InstallDirectory;
        LeadPath.Visibility = Shown(page is SetupPage.Installing or SetupPage.Done);
        AddsText.Text = "A Start menu shortcut, ag1s on your PATH, and an entry in Settings, Apps. No administrator is needed.";
        RoomText.Text = facts.FreeBytes is { } free
            ? $"{SetupFacts.Size(facts.Needed)} needed, {SetupFacts.Size(free)} free on {SetupFacts.Drive(facts.Layout.InstallDirectory)}"
            : $"{SetupFacts.Size(facts.Needed)} needed";
        DataText.Text = facts.Existing
            ? @"Kept. If this version stores the journal in a newer form, AG1 saves a copy in journal\backups on its first start, then upgrades it; an earlier version can open only that copy."
            : "Kept as it is: your sessions, journal and settings stay.";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(DataText, facts.Layout.DataDirectory);
        bool running = facts.Blocker is null && facts.Running.Count > 0;
        BlockerRow.Visibility = Shown(facts.Blocker is not null || running);
        BlockerMark.Show(StepState.Failed);
        BlockerText.Text = facts.Blocker ?? "AG1 Sharp is running from its folder. Close it, then press Try again:";
        RunningText.Text = string.Join("\n", facts.Running);
        RunningText.Visibility = Shown(running);

        bool failed = page == SetupPage.Failed;
        ReasonLabel.Visibility = Shown(failed);
        ReasonCard.Visibility = Shown(failed);
        ReasonText.Text = _model.Reason;
        ShowReasonBar();
        ChangesList.Children.Clear();
        string nothing = _model.CopyRemoved ? "Nothing on this PC was changed: the files copied so far were removed again." : "Nothing on this PC was changed.";
        foreach (string change in _model.Changes.DefaultIfEmpty(nothing))
        {
            ChangesList.Children.Add(ChangeLine(change, _model.Changes.Count > 0));
        }

        AdviceText.Text = _model.Advice;
        NoteText.Text = (page, _model.Note) switch
        {
            (SetupPage.Done, "") when _model.PathAdded => "Open a new terminal to use ag1s.",
            (SetupPage.Installing, "") when !_model.CanCancel => "Putting the new version in place. This part finishes on its own.",
            _ => _model.Note,
        };

        // The buttons: one primary at most, on the right; Cancel or Close beside it.
        string guide = Path.Combine(facts.Layout.InstallDirectory, AppStarter.GuideFile);
        PrimaryButton.Content = page switch
        {
            SetupPage.Welcome when running => "Try again",
            SetupPage.Welcome => facts.Existing ? "Update" : "Install",
            SetupPage.Done => "Open AG1",
            SetupPage.Failed => "Try again",
            _ => "Close",
        };
        PrimaryButton.Visibility = Shown(page switch
        {
            SetupPage.Installing => false,
            SetupPage.Done => File.Exists(_model.DesktopPath),
            _ => true,
        });
        PrimaryButton.IsEnabled = page != SetupPage.Welcome || _model.CanInstall || running;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PrimaryButton, (string)PrimaryButton.Content);
        CancelButton.Content = page switch
        {
            SetupPage.Installing => _model.Cancelling ? "Cancelling…" : "Cancel",
            SetupPage.Failed => "Close",
            _ => "Cancel",
        };
        CancelButton.Visibility = Shown(page is SetupPage.Welcome or SetupPage.Installing or SetupPage.Failed);
        CancelButton.IsEnabled = page != SetupPage.Installing || (_model.CanCancel && !_model.Cancelling);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CancelButton, (string)CancelButton.Content);
        CloseButton.Visibility = Shown(page == SetupPage.Done);
        GuideButton.Visibility = Shown(page == SetupPage.Done && File.Exists(guide));
    }

    private string LeadOf(SetupPage page)
    {
        SetupFacts facts = _model.Facts;
        return page switch
        {
            SetupPage.Welcome when facts.Existing => "This replaces the version installed now, as one whole.",
            SetupPage.Welcome => "A coding agent for Windows 11 that works only in the folders you grant it.",
            SetupPage.Installing => $"Version {facts.Version}, going into",
            SetupPage.Done => $"Version {facts.Version} is in",
            SetupPage.Failed => $"It stopped at “{SetupWindowModel.TitleOf(_model.FailedStep ?? SetupStep.CheckWindows)}”.",
            _ when _model.CopyRemoved => "It stopped while copying the new files.",
            _ => _model.Changes.Count == 0 ? "It stopped before changing anything." : "It stopped before it finished.",
        };
    }

    private static Grid ChangeLine(string text, bool changed)
    {
        var mark = new StepMark { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        mark.Show(changed ? StepState.Done : StepState.Skipped);
        var words = new TextBlock { Style = (Style)Application.Current.Resources["SetupText"], Text = text };
        var line = new Grid { ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(words, 1);
        line.Children.Add(mark);
        line.Children.Add(words);
        return line;
    }

    private async Task PrimaryAsync()
    {
        switch (_model.Page)
        {
            case SetupPage.Welcome when !_model.CanInstall:
                _model.Recheck();
                FocusMain();
                break;
            case SetupPage.Welcome or SetupPage.Failed:
                Task install = _model.InstallAsync();
                FocusMain();
                await install.ConfigureAwait(true);
                FocusMain();
                break;
            case SetupPage.Done:
                Open(_model.DesktopPath);
                Close();
                break;
            default:
                Close();
                break;
        }
    }

    /// <summary>Escape and Cancel: on the welcome and the end pages they close; during the install they ask it to stop.</summary>
    private void Dismiss()
    {
        if (!_model.Cancel())
        {
            Close();
        }
    }

    /// <summary>Opens an installed file as Explorer would; in a sandbox nothing is started.</summary>
    private void Open(string path)
    {
        if (_sandbox is null)
        {
            _ = AppStarter.Open(path);
        }
    }

    private void FocusMain()
    {
        Button target = PrimaryButton.Visibility == Visibility.Visible && PrimaryButton.IsEnabled ? PrimaryButton : CancelButton;
        _ = target.Focus(FocusState.Programmatic);
    }

    /// <summary>The share of the release copied, from the real count of files; the copy step's line is drawn from it.</summary>
    private double CopyShare
    {
        get;
        set
        {
            field = value;
            _copyFill.Width = Math.Max(0, _copyTrack.ActualWidth * value);
        }
    }

    /// <summary>
    /// What is wrong with how the window is dragged and closed, for the rig: no region to drag it by, or its close button inside that
    /// region (a press there would move the window instead).
    /// </summary>
    private string Dragging()
    {
        RectInt32[] caption = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id).GetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption);
        if (caption.Length == 0)
        {
            return "window: no region to drag it by\n";
        }

        double scale = Root.XamlRoot.RasterizationScale;
        Windows.Foundation.Rect close = WindowCloseButton.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, WindowCloseButton.ActualWidth, WindowCloseButton.ActualHeight));
        bool covered = caption.Any(rect => rect.X < (close.Right * scale) - 1 && (close.Left * scale) + 1 < rect.X + rect.Width && rect.Y < (close.Bottom * scale) - 1 && (close.Top * scale) + 1 < rect.Y + rect.Height);
        return covered
            ? string.Create(CultureInfo.InvariantCulture, $"setup.windowclose: at {close.Left * scale:0},{close.Top * scale:0} {close.Width * scale:0}x{close.Height * scale:0}, inside the region the window is dragged by ({string.Join("; ", caption.Select(static rect => $"{rect.X},{rect.Y} {rect.Width}x{rect.Height}"))}), so it cannot be pressed\n")
            : string.Empty;
    }

    /// <summary>The reason card's own thin bar: shown only when the reason is longer than the card, its thumb where the view is.</summary>
    private void ShowReasonBar()
    {
        double extent = ReasonScroll.ExtentHeight;
        double viewport = ReasonScroll.ViewportHeight;
        bool more = extent > viewport + 0.5 && viewport > 0;
        ReasonBar.Visibility = Shown(more);
        if (!more)
        {
            return;
        }

        double track = Math.Max(0, ReasonBar.ActualHeight);
        ReasonThumb.Height = Math.Min(track, Math.Max(12, track * viewport / extent));
        ReasonThumb.Margin = new Thickness(0, (track - ReasonThumb.Height) * ReasonScroll.VerticalOffset / (extent - viewport), 0, 0);
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
