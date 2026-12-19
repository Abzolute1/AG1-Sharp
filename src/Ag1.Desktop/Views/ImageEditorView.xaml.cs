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
    private readonly DisplayPreferences? _preferences;
    private bool _saved;
    private string? _reportedDraft;
    internal bool Cloud { get; private set; }
    private ImagePreferences Preferences => _preferences?.ImagesForSend ?? new ImagePreferences();
    internal bool CanSwitch => !Busy && !_versions.Unsaved;
    private bool Selected => _versions.Selection is { Count: > 0 };
    internal bool Busy => _actions.Busy;
    internal string Prompt => Slot?.Input.Text ?? string.Empty;
    private bool _hasDraft;

    internal bool Keep => Busy || _hasDraft || _actions.HasRecovery || _versions.Unsaved || Selected || _versions.Current?.SavedTurn is null && _versions.Current is not null;
    internal string Hint => _saved || _versions.Current is null ? "Do anything" : Selected ? "Describe the change to the selection" : "Describe what to change";

    public ImageEditorView()
    {
        InitializeComponent();
        _actions = new ImageEditorActions(this, _versions);
        _brush = new ImageBrushSurface(Surface, Tint, [BrushOutline, BrushRing], () => (int)Radius.Value, () => Eraser.IsChecked == true, Changed);
        Viewport.SizeChanged += (_, _) => Fit();
        Radius.ValueChanged += (_, _) => _brush.UpdateBrush();
        SizeChanged += (_, _) => Layout();
        Loaded += (_, _) => Layout();
        Expand.Click += (_, _) => PaintShown(Painting.Visibility != Visibility.Visible);
        FileActions.SaveButton.Click += (_, _) => Faults.Run(_actions.SaveAsync);
        FileActions.AttachButton.Click += (_, _) => Faults.Run(_actions.AttachAsync);
        BackButton.Click += (_, _) => Move(-1);
        NextButton.Click += (_, _) => Move(1);
        FileActions.NewButton.Click += (_, _) => RemovePhoto();
        ClearPhoto.Click += (_, _) => RemovePhoto();
        UndoMask.Click += (_, _) => Paint(undo: true);
        ClearMask.Click += (_, _) => Paint(undo: false);
    }

    internal ImageEditorView(ShellViewModel shell, DisplayPreferences preferences, bool cloud) : this()
    {
        _actions.Bind(shell);
        _preferences = preferences;
        SelectModel(cloud);
    }

    internal void SelectModel(bool cloud)
    {
        Cloud = cloud;
        Present();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    internal void Connect(ImageComposer slot)
    {
        Slot = slot;
        _actions.RestoreDraft();
        Buttons();
        Layout();
    }

    internal void Disconnect()
    {
        _hasDraft = Prompt.Length > 0;
        Slot = null;
    }

    internal void FocusInput() => Slot?.Input.Focus(FocusState.Programmatic);

    internal void Open() => Faults.Run(_actions.OpenFileAsync);

    internal Task<bool> LoadPathAsync(string path) => _actions.LoadPathAsync(path);

    internal void Leave() => _actions.Leave();

    internal Task BackToChatAsync()
    {
        if (!_saved && _versions.Current is not null && CanSwitch)
        {
            return _actions.AttachAsync();
        }

        Leave();
        return Task.CompletedTask;
    }

    internal void Edit(ShownImage picture) => Faults.Run(() => _actions.EditAsync(picture));

    internal Task ImportAsync(Windows.ApplicationModel.DataTransfer.DataPackageView data) => _actions.ImportAsync(data);

    internal void Send()
    {
        if (Busy || string.IsNullOrWhiteSpace(Prompt))
        {
            return;
        }

        if (Prompt.Trim().Length > ImageStudio.MaxPrompt)
        {
            Say("Shorten the description to 4,000 characters.");
            return;
        }

        if (Cloud && !Preferences.Cloud)
        {
            Say("OpenAI Images is off. Choose another model or enable it in Settings under Models.");
            return;
        }

        Faults.Run(_actions.RenderAsync);
    }

    internal void Escape()
    {
        if (Busy)
        {
            Cancel();
        }
        else if (Painting.Visibility == Visibility.Visible)
        {
            PaintShown(false);
        }
        else if (_versions.Unsaved)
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
        ImagePreferences preferences = Preferences;
        bool edit = !_saved || Domain.Providers.ImageIntent.Read(typed, hasSource: true) == Domain.Providers.ImagePurpose.Edit;
        Painting.Visibility = Visibility.Collapsed;
        return _versions.Request(Cloud, typed, preferences.Size(Cloud), preferences.Port, preferences.Model, preferences.Cloud, useCurrent: edit);
    }

    internal void ShowImage(bool saved = false)
    {
        _saved = saved;
        Present();
    }

    internal void Say(string text)
    {
        // WinUI can deliver TextChanged after restoring an interrupted draft. Keep the notice until the owner edits it.
        _reportedDraft = !Busy && text.Length > 0 ? Prompt : null;
        Feedback.Text = text;
        Status.Visibility = Visible(text.Length > 0);
        Buttons();
        Slot?.Activity?.Invoke();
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
        bool small = ActualWidth < 396;
        Grid.SetRow(Radius, small ? 1 : 0);
        Grid.SetColumn(Radius, small ? 0 : 1);
        Grid.SetColumnSpan(Radius, small ? 5 : 1);
        Fit();
    }

    private void PaintShown(bool show)
    {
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

    private void RemovePhoto()
    {
        _saved = false;
        _versions.StartNew();
        Present();
        FocusInput();
    }

    private void Move(int change)
    {
        _saved = false;
        _versions.Move(change);
        Present();
    }

    private void Present()
    {
        ImageCanvasBody? image = _saved ? null : _versions.Current;
        Thumb.Source = Photo.Source = image is null ? null : Transcript.Pictures.Bitmap(image.PreviewWidth, image.PreviewHeight, image.Pixels.ToArray());
        Expand.Visibility = Visible(image is not null);
        Painting.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visible(_versions.Count > 0);
        _brush.Use(_saved ? null : _versions.Selection);
        Eraser.IsChecked = false;
        VersionNumber.Text = image is null ? "New" : string.Create(CultureInfo.InvariantCulture, $"{_versions.Index + 1} / {_versions.Count}");
        Changed();
    }

    internal void PromptChanged()
    {
        if (!Busy && !string.Equals(_reportedDraft, Prompt, StringComparison.Ordinal))
        {
            Changed();
        }
    }

    private void Changed()
    {
        _actions.ResetConfirmations();
        if (!Busy)
        {
            _reportedDraft = null;
            Feedback.Text = string.Empty;
            Status.Visibility = Visibility.Collapsed;
        }

        Buttons();
    }

    private void Buttons()
    {
        bool image = !_saved && _versions.Current is not null;
        bool painting = Painting.Visibility == Visibility.Visible;
        if (Slot is { } slot)
        {
            slot.Input.PlaceholderText = Hint;
            slot.Input.IsReadOnly = Busy;
            FileActions.AttachButton.Visibility = Visible(slot.Attach is not null && !_versions.Unsaved);
        }

        bool expanded = painting || _versions.Unsaved;
        ClearPhoto.Visibility = Visible(image && !expanded);
        FileActions.Visibility = Visible(image && expanded);
        Versions.Visibility = Visible(expanded && (_versions.Count > 1 || _versions.CanGoBack));
        Preview.Visibility = Visible(!_actions.Drawing && image);
        Scroller.IsEnabled = !Busy;
        BackButton.IsEnabled = _versions.CanGoBack;
        NextButton.IsEnabled = _versions.CanGoForward;
        ClearMask.IsEnabled = Selected;
        UndoMask.IsEnabled = _versions.Selection?.CanUndo == true;
        Progress.Visibility = Visible(Busy);
        Progress.IsActive = Busy;
        EditLabel.Text = painting ? "Done selecting" : Selected ? "Edit selection" : _versions.Unsaved ? "Select area" : "Reference image";
        string label = expanded || Selected ? EditLabel.Text : "Select an area in the reference image";
        AutomationProperties.SetName(Expand, label);
        ToolTipService.SetToolTip(Expand, label);
        ImageInfo.Text = _versions.Current is { } frame
            ? string.Create(CultureInfo.InvariantCulture, $"{frame.Width} × {frame.Height}{(frame.Resized ? " · Resized locally" : string.Empty)}") : string.Empty;
        PaintHint.Text = Selected ? "Only the painted area will change." : "Paint the area to change, or leave it empty to edit the whole image.";
        Visibility = Visible(!_actions.Drawing && image || Status.Visibility == Visibility.Visible);
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}
