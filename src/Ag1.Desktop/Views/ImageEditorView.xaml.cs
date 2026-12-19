using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>Inline controls for one draft. The same instance moves from the start into the newly opened chat.</summary>
internal sealed partial class ImageEditorView : UserControl
{
    private readonly ImageVersions _versions = new();
    private readonly ImageBrushSurface _brush;
    private readonly ImageEditorActions _actions;
    internal ImageComposer? Slot { get; private set; }
    private bool Cloud => Service.SelectedIndex == 1;
    private bool Selected => _versions.Selection is { Count: > 0 };
    private bool Busy => _actions.Busy;
    internal string Prompt => Slot?.Input.Text ?? string.Empty;
    internal ImageBar Bar { get; } = new();
    private bool _hasDraft;

    internal bool Keep => Busy || _hasDraft || _actions.HasRecovery || _versions.Unsaved || Selected || _versions.Current?.SavedTurn is null && _versions.Current is not null;
    internal string Hint => _versions.Current is null ? "Describe an image" : Selected ? "Describe the change to the selection" : "Describe what to change";

    public ImageEditorView()
    {
        InitializeComponent();
        _actions = new ImageEditorActions(this, _versions);
        _brush = new ImageBrushSurface(Surface, Tint, [BrushOutline, BrushRing], () => (int)Radius.Value, () => Eraser.IsChecked == true, Changed);
        Viewport.SizeChanged += (_, _) => Fit();
        Radius.ValueChanged += (_, _) => _brush.UpdateBrush();
        SizeChanged += (_, _) => Layout();
        Loaded += (_, _) => Layout();
        Bar.OpenButton.Click += (_, _) => Open();
        Bar.LeaveButton.Click += (_, _) => _actions.Leave();
        Bar.SendButton.Click += (_, _) => Send();
        Bar.StopButton.Click += (_, _) => Cancel();
        Bar.OptionsButton.Click += (_, _) => OptionsShown(Settings.Visibility != Visibility.Visible);
        Expand.Click += (_, _) => PaintShown(Painting.Visibility != Visibility.Visible);
        SaveButton.Click += (_, _) => Faults.Run(_actions.SaveAsync);
        AttachButton.Click += (_, _) => Faults.Run(_actions.AttachAsync);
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
        _actions.Bind(shell, preferences);
        Port.Text = preferences.ImagePort.ToString(CultureInfo.InvariantCulture);
        Provider();
        Present();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    internal void Connect(ImageComposer slot)
    {
        Slot = slot;
        Consent.IsChecked = false;
        _actions.RestoreDraft();
        Buttons();
        Layout();
    }

    internal void Disconnect()
    {
        _hasDraft = Prompt.Length > 0;
        Slot = null;
        Consent.IsChecked = false;
    }

    internal void FocusInput() => Slot?.Input.Focus(FocusState.Programmatic);

    internal void Open() => Faults.Run(_actions.OpenFileAsync);

    internal void Edit(ShownImage picture) => Faults.Run(() => _actions.EditAsync(picture));

    internal Task ImportAsync(Windows.ApplicationModel.DataTransfer.DataPackageView data) => _actions.ImportAsync(data);

    internal void Send()
    {
        if (Busy || string.IsNullOrWhiteSpace(Prompt))
        {
            return;
        }

        if (Bar.SendButton.IsEnabled)
        {
            Faults.Run(_actions.RenderAsync);
            return;
        }

        Say(Prompt.Trim().Length > ImageStudio.MaxPrompt ? "Shorten the description to 4,000 characters."
            : !Cloud ? "Choose a local port from 1024 to 65535."
            : string.IsNullOrWhiteSpace(Model.Text) ? "Enter the OpenAI image model ID."
            : "Confirm this request before sending it to OpenAI.");
    }

    internal void Escape()
    {
        if (Busy)
        {
            Cancel();
        }
        else if (Settings.Visibility == Visibility.Visible)
        {
            OptionsShown(false);
        }
        else if (Painting.Visibility == Visibility.Visible)
        {
            PaintShown(false);
        }
        else
        {
            _actions.Leave();
        }
    }

    internal void Cancel()
    {
        _actions.Cancel();
        Buttons();
    }

    internal ImageRenderBody TakeRequest(string typed)
    {
        _ = ValidPort(out int port);
        ImageRenderBody request = _versions.Request(Cloud, typed, SizeOfRequest(), port, Model.Text, Consent.IsChecked == true);
        Consent.IsChecked = false;
        Settings.Visibility = Painting.Visibility = Visibility.Collapsed;
        return request;
    }

    internal void ShowImage()
    {
        Settings.Visibility = Visibility.Collapsed;
        Present();
    }

    internal void Say(string text)
    {
        Feedback.Text = text;
        Status.Visibility = Visible(text.Length > 0);
        Buttons();
        if (text.Length > 0)
        {
            Status.StartBringIntoView();
        }
    }

    private void Layout()
    {
        if (Slot is null || ActualWidth < 1)
        {
            return;
        }

        double height = (XamlRoot?.Content as FrameworkElement)?.ActualHeight ?? 720;
        Scroller.MaxHeight = Math.Clamp(height * 0.45, 96, 400);
        Viewport.Height = Math.Clamp(Scroller.MaxHeight - 158, 140, 248);
        Slot.Input.MaxHeight = Math.Clamp(height * 0.20, 60, 180);
        bool narrow = ActualWidth < 598;
        Options.ColumnSpacing = narrow ? 0 : 8;
        Options.RowSpacing = narrow ? 8 : 0;
        Place(ProviderField, 0, narrow);
        Place(ConnectionField, 1, narrow);
        Place(SizeField, 2, narrow);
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
        ConnectionLabel.Text = Cloud ? "Image model ID" : "Local port";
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
        _actions.ResetConfirmations();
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
        if (Slot is { } slot)
        {
            slot.Input.PlaceholderText = Hint;
            slot.Input.IsReadOnly = Busy;
            AttachButton.Visibility = Visible(slot.Attach is not null);
        }

        Consent.Visibility = Visible(Cloud && !_actions.Drawing);
        Preview.Visibility = Visible(!_actions.Drawing && _versions.Count > 0);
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
        Bar.StopButton.IsEnabled = _actions.CanStop;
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
        Visibility = Visible(!_actions.Drawing && (options || Cloud || _versions.Count > 0) || Status.Visibility == Visibility.Visible);
    }

    private bool ValidPort(out int port) =>
        int.TryParse(Port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}
