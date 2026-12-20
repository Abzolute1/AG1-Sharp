using System.ComponentModel;
using System.Globalization;
using Ag1.Cli.Setup;
using Ag1.Installer.Views;
using Ag1.Setup;
using Ag1.Setup.Art;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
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
    private SetupPage? _lastPage;
    private readonly SetupWindowModel _model;
    private readonly SetupSandbox? _sandbox;
    private readonly List<(StepRow Row, Grid Line, StepMark Mark, TextBlock Title, TextBlock Detail)> _rows = [];
    private readonly Microsoft.UI.Xaml.Shapes.Rectangle _copyFill = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid _copyTrack = new() { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1), Visibility = Visibility.Collapsed };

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
        SetupLayout.Chrome(this, DragBar, factor, sandbox is not null);
        AppWindow.Closing += (_, args) =>
        {
            if (_model.Page == SetupPage.Installing)
            {
                args.Cancel = true;
                Dismiss();
            }
        };

        BuildSteps();
        Root.ActualThemeChanged += (_, _) => RefreshSteps();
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
        Root.Loaded += (_, _) =>
        {
            RefreshSteps();
            FocusMain();
        };
    }

    private void Fit(Size available)
    {
        bool shortWindow = available.Height < SetupLayout.WindowHeight - 1;
        bool narrow = available.Width < 580;
        bool compact = shortWindow || narrow;
        double inset = compact ? 20 : 48;

        // Give up decoration before wrapping the instructions into a narrow column.
        double art = available.Width >= 820 ? Math.Min(300, available.Width - 620) : 0;
        ArtColumn.Width = new GridLength(art);
        ArtPanel.Visibility = Shown(art > 0);
        Brand.Margin = new Thickness(inset, 0, 0, 0);
        PageContent.Padding = new Thickness(inset, compact ? 8 : 24, inset, compact ? 8 : 12);
        WelcomePanel.Margin = new Thickness(0, compact ? 12 : 24, 0, 0);
        WelcomePanel.Spacing = compact ? 8 : 12;
        StepsPanel.Margin = new Thickness(0, compact ? 8 : 28, 0, 0);
        EndPanel.Margin = new Thickness(0, compact ? 12 : 24, 0, 0);
        ReasonScroll.MaxHeight = shortWindow ? 88 : 120;
        foreach (var entry in _rows)
        {
            entry.Line.Height = compact ? 28 : 32;
        }

        Footer.Padding = new Thickness(inset, compact ? 8 : 16, inset, compact ? 12 : 32);
        Footer.ColumnSpacing = compact ? 12 : 24;
        // At the smallest widths the Done page has three buttons. Give its note a full line.
        Grid.SetRow(Actions, narrow ? 1 : 0);
        Grid.SetColumnSpan(NoteText, narrow ? 2 : 1);
        NoteText.Margin = new Thickness(0, 0, 0, narrow ? 4 : 0);
    }

    private void StartPage(SetupPage page)
    {
        if (page != _lastPage)
        {
            _lastPage = page;
            // A scroll position from a previous page must never hide the next heading.
            _ = Body.ChangeView(null, 0, null, disableAnimation: true);
            _ = ReasonScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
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
                // Use the real share of copied files, including when the window is resized.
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

    private void RefreshSteps()
    {
        _copyTrack.Background = (Brush)Palette.Of(Root, "SetupBorderBrush");
        _copyFill.Fill = (Brush)Palette.Of(Root, "SetupAccentBrush");
        foreach (StepRow row in _model.Steps)
        {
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
        string? status = row.State switch
        {
            StepState.Running => "SetupAccentBrush",
            StepState.Failed => "SetupDestructiveBrush",
            StepState.Waiting or StepState.Skipped => "SetupSubtleBrush",
            _ => null,
        };
        title.Foreground = (Brush)Palette.Of(Root, status ?? "SetupForegroundBrush");
        detail.Foreground = (Brush)Palette.Of(Root, status ?? "SetupSubtleBrush");
        title.FontWeight = row.State == StepState.Running ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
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
        AddsText.Text = "Adds a Start menu shortcut, puts ag1s on your PATH and lists AG1 Sharp in Settings → Apps.";
        RoomText.Text = facts.FreeBytes is { } free
            ? $"{SetupFacts.Size(facts.Needed)} needed, {SetupFacts.Size(free)} free on {SetupFacts.Drive(facts.Layout.InstallDirectory)}"
            : $"{SetupFacts.Size(facts.Needed)} needed";
        DataText.Text = facts.Existing
            ? @"AG1 keeps your data. Before upgrading the journal on first launch, it saves a copy in journal\backups. Older versions can only open that copy."
            : "Setup keeps your sessions, journal and settings.";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(DataText, facts.Layout.DataDirectory);
        bool running = facts.Blocker is null && facts.Running.Count > 0;
        BlockerRow.Visibility = Shown(facts.Blocker is not null || running);
        BlockerMark.Show(StepState.Failed);
        BlockerText.Text = facts.Blocker ?? "Close AG1 Sharp and the processes below, then select Try again.";
        RunningText.Text = string.Join("\n", facts.Running);
        RunningText.Visibility = Shown(running);

        bool failed = page == SetupPage.Failed;
        ReasonLabel.Visibility = Shown(failed);
        ReasonCard.Visibility = Shown(failed);
        ReasonText.Text = _model.Reason;
        ShowReasonBar();
        ChangesList.Children.Clear();
        string nothing = _model.CopyRemoved ? "Setup removed the files it copied. No changes remain." : "Nothing on this PC was changed.";
        foreach (string change in _model.Changes.DefaultIfEmpty(nothing))
        {
            ChangesList.Children.Add(SetupLayout.ChangeLine(change, _model.Changes.Count > 0));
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
            SetupPage.Welcome when facts.Existing => "Setup will replace your current version of AG1 Sharp.",
            SetupPage.Welcome => "Install the coding agent for your Windows account. No administrator access needed.",
            SetupPage.Installing => $"Installing version {facts.Version} in",
            SetupPage.Done => $"Version {facts.Version} is ready in",
            SetupPage.Failed => $"Setup stopped at “{SetupWindowModel.TitleOf(_model.FailedStep ?? SetupStep.CheckWindows)}”.",
            _ when _model.CopyRemoved => "You cancelled while setup was copying files.",
            _ => _model.Changes.Count == 0 ? "Setup stopped before making any changes." : "Setup stopped before all steps were complete.",
        };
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
