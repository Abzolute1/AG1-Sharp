using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>Inline controls for one draft. The same instance moves from the start into the newly opened chat.</summary>
internal sealed partial class ImageEditorView : UserControl
{
    private readonly ImageVersions _versions = new();
    private readonly ImageBrushSurface _brush;
    private readonly ShellViewModel? _shell;
    private readonly DisplayPreferences? _preferences;
    private ImageComposer? _slot;
    private CancellationTokenSource? _operation;
    private object? _confirmOldest;
    private bool _confirmClose;
    private bool _busyDrawing;
    private string? _restore;
    private bool Cloud => Service.SelectedIndex == 1;
    private bool Selected => _versions.Selection is { Count: > 0 };
    private bool Busy => _operation is not null;
    private string Prompt => _slot?.Input.Text ?? string.Empty;
    internal ImageBar Bar { get; } = new();
    internal bool Keep => Busy || _versions.Unsaved || Selected;
    internal string Hint => _versions.Current is null ? "Describe an image" : Selected ? "Describe the change to the selection" : "Describe what to change";

    public ImageEditorView()
    {
        InitializeComponent();
        _brush = new ImageBrushSurface(Surface, Tint, [BrushOutline, BrushRing], () => (int)Radius.Value, () => Eraser.IsChecked == true, Changed);
        Viewport.SizeChanged += (_, _) => Fit();
        Radius.ValueChanged += (_, _) => _brush.UpdateBrush();
        SizeChanged += (_, _) => Layout();
        Loaded += (_, _) => Layout();
        Bar.OpenButton.Click += (_, _) => Open();
        Bar.LeaveButton.Click += (_, _) => Leave();
        Bar.SendButton.Click += (_, _) => Send();
        Bar.StopButton.Click += (_, _) => Cancel();
        Bar.OptionsButton.Click += (_, _) => OptionsShown(Settings.Visibility != Visibility.Visible);
        Expand.Click += (_, _) => PaintShown(Painting.Visibility != Visibility.Visible);
        SaveButton.Click += (_, _) => Faults.Run(SaveAsync);
        AttachButton.Click += (_, _) => Faults.Run(AttachAsync);
        BackButton.Click += (_, _) => Move(-1);
        NextButton.Click += (_, _) => Move(1);
        NewButton.Click += (_, _) =>
        {
            _versions.StartNew();
            Present();
            FocusInput();
        };
        UndoMask.Click += (_, _) => Paint(undo: true);
        ClearMask.Click += (_, _) => Paint(undo: false);
        Service.SelectionChanged += (_, _) => Provider();
        Model.TextChanged += (_, _) => Changed();
        Port.TextChanged += (_, _) => Changed();
        Sizes.SelectionChanged += (_, _) => Changed();
        Consent.Checked += (_, _) => Buttons();
        Consent.Unchecked += (_, _) => Buttons();
    }

    internal ImageEditorView(ShellViewModel shell, DisplayPreferences preferences) : this()
    {
        _shell = shell;
        _preferences = preferences;
        Port.Text = preferences.ImagePort.ToString(CultureInfo.InvariantCulture);
        Provider();
        Present();
    }

    internal void Connect(ImageComposer slot)
    {
        _slot = slot;
        Consent.IsChecked = false;
        RestoreDraft();
        Buttons();
        Layout();
    }

    internal void Disconnect()
    {
        _slot = null;
        Consent.IsChecked = false;
    }

    private void FocusInput() => _slot?.Input.Focus(FocusState.Programmatic);

    private void Layout()
    {
        if (_slot is null || ActualWidth < 1)
        {
            return;
        }

        double height = (XamlRoot?.Content as FrameworkElement)?.ActualHeight ?? 720;
        Scroller.MaxHeight = Math.Clamp(height * 0.45, 96, 400);
        Viewport.Height = Math.Clamp(Scroller.MaxHeight - 158, 140, 248);
        _slot.Input.MaxHeight = Math.Clamp(height * 0.20, 60, 180);
        bool narrow = ActualWidth < 598;
        Options.ColumnSpacing = narrow ? 0 : 8;
        Place(Service, 0, narrow);
        Place(Cloud ? Model : Port, 1, narrow);
        Place(Sizes, 2, narrow);
        bool small = ActualWidth < 396;
        Grid.SetRow(Radius, small ? 1 : 0);
        Grid.SetColumn(Radius, small ? 0 : 1);
        Grid.SetColumnSpan(Radius, small ? 5 : 1);
        Fit();
    }

    private static void Place(FrameworkElement control, int position, bool narrow)
    {
        Grid.SetColumn(control, narrow ? 0 : position);
        Grid.SetColumnSpan(control, narrow ? 3 : 1);
        Grid.SetRow(control, narrow ? position : 0);
    }

    private void OptionsShown(bool show)
    {
        Settings.Visibility = Visible(show);
        if (show)
        {
            Painting.Visibility = Visibility.Collapsed;
            Scroller.ChangeView(null, 0, null, disableAnimation: true);
        }

        Buttons();
        Layout();
        if (!show)
        {
            FocusInput();
        }
    }

    private void PaintShown(bool show)
    {
        Settings.Visibility = Visibility.Collapsed;
        Painting.Visibility = Visible(show);
        Buttons();
        if (show)
        {
            Fit();
            Surface.Focus(FocusState.Programmatic);
        }
        else
        {
            FocusInput();
        }
    }

    private void Fit()
    {
        if (_versions.Current is { } picture && Viewport.ActualWidth > 0 && Viewport.ActualHeight > 0)
        {
            double scale = Math.Min(Viewport.ActualWidth / picture.Width, Viewport.ActualHeight / picture.Height);
            Surface.Width = Math.Max(1, picture.Width * scale);
            Surface.Height = Math.Max(1, picture.Height * scale);
        }
    }

    private void Provider()
    {
        Model.Visibility = Visible(Cloud);
        Port.Visibility = Visible(!Cloud);
        Consent.Visibility = Visible(Cloud);
        Sizes.ItemsSource = Cloud
            ? new[] { "Square · 1024 × 1024", "Landscape · 1536 × 1024", "Portrait · 1024 × 1536" }
            : new[] { "Square · 512 × 512", "Landscape · 768 × 512", "Portrait · 512 × 768", "Square · 1024 × 1024" };
        Sizes.SelectedIndex = Shape();
        Notice.Text = Cloud
            ? "Uses your saved OpenAI key. API charges are separate from your subscription. AG1 blocks requests when a spend limit is set."
            : "Uses the model loaded on this PC. Check that the port matches your trusted WebUI or sd-server.";
        Layout();
        Changed();
    }

    private int Shape() => _versions.Current is not { } image ? 0 :
        image.Width * 5 > image.Height * 6 ? 1 : image.Height * 5 > image.Width * 6 ? 2 : 0;

    private (int Width, int Height) SizeOfRequest() => (Cloud, Sizes.SelectedIndex) switch
    {
        (true, 1) => (1536, 1024),
        (true, 2) => (1024, 1536),
        (true, _) or (false, 3) => (1024, 1024),
        (false, 1) => (768, 512),
        (false, 2) => (512, 768),
        _ => (512, 512),
    };

    private void Paint(bool undo)
    {
        if (undo)
        {
            _versions.Selection?.Undo();
        }
        else
        {
            _versions.Selection?.Clear();
        }

        _brush.Draw();
        Changed();
    }

    private void Move(int change)
    {
        _versions.Move(change);
        Present();
    }

    private void Present()
    {
        ImageCanvasBody? image = _versions.Current;
        Thumb.Source = Photo.Source = image is null ? null : Transcript.Pictures.Bitmap(image.PreviewWidth, image.PreviewHeight, image.Pixels.ToArray());
        Expand.Visibility = Visible(image is not null);
        FileActions.Visibility = Visible(image is not null);
        Painting.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visible(_versions.Count > 0);
        _brush.Use(_versions.Selection);
        Eraser.IsChecked = false;
        if (image is not null && (image.Width != SizeOfRequest().Width || image.Height != SizeOfRequest().Height))
        {
            Sizes.SelectedIndex = Shape();
        }

        ConsentText.Text = image is null ? "Send this prompt to OpenAI once. API charges apply." : "Send this prompt, image and selection to OpenAI once. API charges apply.";
        AutomationProperties.SetName(Consent, ConsentText.Text);
        VersionNumber.Text = image is null ? "New" : string.Create(CultureInfo.InvariantCulture, $"{_versions.Index + 1} / {_versions.Count}");
        Versions.Visibility = Visible(_versions.Count > 1 || _versions.CanGoBack);
        Changed();
    }

    internal void PromptChanged()
    {
        if (!Busy)
        {
            Changed();
        }
    }

    private void Changed()
    {
        Consent.IsChecked = false;
        _confirmOldest = null;
        _confirmClose = false;
        if (!Busy)
        {
            Feedback.Text = string.Empty;
            Status.Visibility = Visibility.Collapsed;
        }

        Buttons();
    }

    private void Buttons()
    {
        bool image = _versions.Current is not null;
        bool options = Settings.Visibility == Visibility.Visible;
        bool painting = Painting.Visibility == Visibility.Visible;
        if (_slot is { } slot)
        {
            slot.Input.PlaceholderText = Hint;
            slot.Input.IsReadOnly = Busy;
            AttachButton.Visibility = Visible(slot.Attach is not null);
        }

        Consent.Visibility = Visible(Cloud && !_busyDrawing);
        Preview.Visibility = Visible(!_busyDrawing && _versions.Count > 0);
        Scroller.IsEnabled = !Busy;
        Bar.OpenButton.IsEnabled = Bar.OptionsButton.IsEnabled = Bar.LeaveButton.IsEnabled = !Busy;
        BackButton.IsEnabled = _versions.CanGoBack;
        NextButton.IsEnabled = _versions.CanGoForward;
        ClearMask.IsEnabled = Selected;
        UndoMask.IsEnabled = _versions.Selection?.CanUndo == true;
        string send = !image ? "Generate image" : Selected ? "Edit selection" : "Edit whole image";
        AutomationProperties.SetName(Bar.SendButton, send);
        ToolTipService.SetToolTip(Bar.SendButton, send + " (Enter)");
        Bar.SendButton.IsEnabled = !Busy && Prompt.Trim().Length is > 0 and <= ImageStudio.MaxPrompt && Sizes.SelectedIndex >= 0
            && (Cloud ? Consent.IsChecked == true && !string.IsNullOrWhiteSpace(Model.Text) : ValidPort(out _));
        Bar.SendButton.Visibility = Visible(!Busy);
        Bar.StopButton.Visibility = Visible(Busy);
        Bar.StopButton.IsEnabled = _operation?.IsCancellationRequested != true;
        string shape = Sizes.SelectedIndex switch { 1 => "Landscape", 2 => "Portrait", 3 => "1024 × 1024", _ => "Square" };
        string model = Cloud ? "OpenAI" : string.Equals(Port.Text, "7860", StringComparison.Ordinal) ? "Local" : "Local " + Port.Text;
        Bar.Description.Text = options ? "Done" : model + " · " + shape;
        ToolTipService.SetToolTip(Bar.OptionsButton, options ? "Close image settings" : (Cloud ? Model.Text : "Local WebUI · " + Port.Text) + " · " + Sizes.SelectedItem);
        Progress.Visibility = Visible(Busy);
        Progress.IsActive = Busy;
        EditLabel.Text = painting ? "Done selecting" : Selected ? "Edit selection" : "Select area";
        AutomationProperties.SetName(Expand, EditLabel.Text);
        ImageInfo.Text = _versions.Current is { } frame
            ? string.Create(CultureInfo.InvariantCulture, $"{frame.Width} × {frame.Height}{(frame.Resized ? " · Resized locally" : string.Empty)}") : string.Empty;
        PaintHint.Text = Selected ? "Only the painted area will change." : "Paint the area to change, or leave it empty to edit the whole image.";
        Visibility = Visible(!_busyDrawing && (options || Cloud || _versions.Count > 0) || Status.Visibility == Visibility.Visible);
    }

    private bool ValidPort(out int port) =>
        int.TryParse(Port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}
