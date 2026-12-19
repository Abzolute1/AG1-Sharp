using System.Globalization;
using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>One private editing session. Only the owner can submit a picture, save a copy or put one in a draft.</summary>
internal sealed partial class ImageEditorView : UserControl
{
    private readonly ImageVersions _versions = new();
    private readonly ImageBrushSurface _brush;
    private readonly ContentDialog _dialog = new();
    private ImageEditorClient? _client;
    private Func<ImageCanvasBody, CancellationToken, Task<bool>>? _attach;
    private CancellationTokenSource? _operation;
    private bool _confirmClose;
    private object? _confirmOldest;
    private bool _leaving;
    private bool Cloud => Service.SelectedIndex == 1;
    private bool Busy => _operation is not null;

    public ImageEditorView()
    {
        InitializeComponent();
        _brush = new ImageBrushSurface(Surface, Tint, [BrushOutline, BrushRing], () => (int)Radius.Value, () => Eraser.IsChecked == true, Changed);
        Viewport.SizeChanged += (_, _) => Fit();
        Radius.ValueChanged += (_, _) => _brush.UpdateBrush();
        OpenButton.Click += (_, _) => Faults.Run(OpenFileAsync);
        AttachButton.Click += (_, _) => Faults.Run(AttachAsync);
        BackButton.Click += (_, _) => Move(-1);
        NextButton.Click += (_, _) => Move(1);
        NewButton.Click += (_, _) =>
        {
            _versions.StartNew();
            Prompt.Text = string.Empty;
            Present();
            Prompt.Focus(FocusState.Programmatic);
        };
        UndoMask.Click += (_, _) => Paint(undo: true);
        ClearMask.Click += (_, _) => Paint(undo: false);
        Service.SelectionChanged += (_, _) => Provider();
        Model.TextChanged += (_, _) => Changed();
        Port.TextChanged += (_, _) => Changed();
        Prompt.TextChanged += (_, _) => Changed();
        Sizes.SelectionChanged += (_, _) => Changed();
        Consent.Checked += (_, _) => Buttons();
        Consent.Unchecked += (_, _) => Buttons();
        _dialog.PrimaryButtonClick += (_, args) => { args.Cancel = true; Faults.Run(RenderAsync); };
        _dialog.SecondaryButtonClick += (_, args) => { args.Cancel = true; Faults.Run(SaveAsync); };
        _dialog.Closing += Closing;
    }

    public static async Task OpenAsync(FrameworkElement view, ShellViewModel? shell, ComposerAttachments? attachments = null)
    {
        if (view.XamlRoot is not { } root || shell is null)
        {
            return;
        }

        var editor = new ImageEditorView { _client = shell.OpenImageEditor() };
        if (attachments is not null && view is ComposerView composer && shell.Conversation is { } origin)
        {
            editor._attach = async (image, token) =>
            {
                if (!ReferenceEquals(origin, composer.Context?.Shell.Conversation))
                {
                    return false;
                }

                string path = await ComposerImages.StageAsync(image.Png, TimeProvider.System, token).ConfigureAwait(true);
                if (!ReferenceEquals(origin, composer.Context?.Shell.Conversation))
                {
                    return false;
                }

                await attachments.AttachPathsAsync([path]).ConfigureAwait(true);
                return origin.Attachments.Items.Any(item => string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
            };
        }

        editor.AttachButton.Visibility = Visible(editor._attach is not null);
        RoutedEventHandler onUnload = (_, _) => editor.Leave();
        view.Unloaded += onUnload;
        try
        {
            await editor.ShowAsync(root).ConfigureAwait(true);
        }
        finally
        {
            view.Unloaded -= onUnload;
        }
    }

    private async Task ShowAsync(XamlRoot root)
    {
        _dialog.XamlRoot = root;
        _dialog.Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style;
        _dialog.PrimaryButtonStyle = Application.Current.Resources["Ag1PrimaryButton"] as Style;
        _dialog.Content = this;
        _dialog.Title = "Images";
        _dialog.PrimaryButtonText = "Generate image";
        _dialog.SecondaryButtonText = "Save as…";
        _dialog.CloseButtonText = "Close";
        _dialog.Resources["ContentDialogMaxWidth"] = 916d;
        _dialog.Opened += (_, _) => Prompt.Focus(FocusState.Programmatic);
        Windows.Foundation.TypedEventHandler<XamlRoot, XamlRootChangedEventArgs> adjust = (current, _) => Layout(current);
        root.Changed += adjust;
        try
        {
            Layout(root);
            Provider();
            Present();
            if (_client is null)
            {
                Feedback.Text = "Connect to AG1 and open Images again.";
            }

            _ = await _dialog.ShowAsync();
        }
        finally
        {
            root.Changed -= adjust;
            _dialog.Content = null;
            Leave();
        }
    }

    private void Layout(XamlRoot root)
    {
        Width = Math.Clamp(root.Size.Width - 112, 268, 852);
        Scroller.MaxHeight = Math.Clamp(root.Size.Height - 236, 160, 590);
        bool narrow = Width < 734;
        OptionsColumn.Width = new GridLength(narrow ? 0 : 300);
        Body.ColumnSpacing = narrow ? 0 : 20;
        Grid.SetColumn(Settings, narrow ? 0 : 1);
        Grid.SetRow(Settings, narrow ? 1 : 0);
        Viewport.Height = Math.Clamp(root.Size.Height - 394, 168, narrow ? 238 : 344);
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
            ? "Uses your saved OpenAI key. API charges apply outside AG1’s cost totals. Spending limits block this option."
            : "Uses the checkpoint loaded in WebUI on this PC. Choose a trusted server with its API enabled.";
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
        Photo.Source = image is null ? null : Transcript.Pictures.Bitmap(image.PreviewWidth, image.PreviewHeight, image.Pixels.ToArray());
        Empty.Visibility = Visible(image is null);
        Surface.Visibility = PaintTools.Visibility = Visible(image is not null);
        _brush.Use(_versions.Selection);
        Eraser.IsChecked = false;
        Prompt.PlaceholderText = image is null ? "Describe the image you want to make" : "Describe what should change";
        if (image is not null)
        {
            Sizes.SelectedIndex = Shape();
        }

        ConsentText.Text = image is null ? "Send this prompt to OpenAI once." : "Send the prompt, full image and any selection to OpenAI once.";
        AutomationProperties.SetName(Consent, ConsentText.Text);
        VersionNumber.Text = image is null ? "New" : string.Create(CultureInfo.InvariantCulture, $"{_versions.Index + 1} / {_versions.Count}");
        Versions.Visibility = Visible(_versions.Count > 1 || _versions.CanGoBack);
        Fit();
        Changed();
    }

    private void Changed()
    {
        Consent.IsChecked = false;
        _confirmOldest = null;
        _confirmClose = false;
        if (!Busy)
        {
            Feedback.Text = string.Empty;
        }

        Buttons();
    }

    private void Buttons()
    {
        bool ready = !Busy && _client is not null;
        bool image = _versions.Current is not null;
        bool selected = _versions.Selection is { Count: > 0 };
        Scroller.IsEnabled = !Busy;
        OpenButton.IsEnabled = ready;
        NewButton.IsEnabled = image || Prompt.Text.Length > 0;
        AttachButton.IsEnabled = image && _attach is not null;
        BackButton.IsEnabled = _versions.CanGoBack;
        NextButton.IsEnabled = _versions.CanGoForward;
        ClearMask.IsEnabled = selected;
        UndoMask.IsEnabled = _versions.Selection?.CanUndo == true;
        _dialog.PrimaryButtonText = !image ? "Generate image" : selected ? "Edit selection" : "Edit whole image";
        _dialog.IsPrimaryButtonEnabled = ready && !string.IsNullOrWhiteSpace(Prompt.Text) && Sizes.SelectedIndex >= 0
            && (Cloud ? Consent.IsChecked == true && !string.IsNullOrWhiteSpace(Model.Text) : ValidPort(out _));
        _dialog.IsSecondaryButtonEnabled = image && !Busy;
        _dialog.CloseButtonText = Busy ? "Stop waiting" : "Close";
        Progress.Visibility = Visible(Busy);
        Progress.IsIndeterminate = Busy;
        ImageInfo.Text = _versions.Current is { } frame
            ? string.Create(CultureInfo.InvariantCulture, $"{frame.Width} × {frame.Height}{(frame.Resized ? " · Resized locally" : string.Empty)}. ")
              + (selected ? "Only the painted area will change." : "Paint to edit a region or leave the image unmarked to edit it all.")
            : "Images you open stay on this PC until you send them. PNG, JPEG, WebP or BMP up to 8 MB.";
    }

    private bool ValidPort(out int port) =>
        int.TryParse(Port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private bool Room(object action)
    {
        _confirmClose = false;
        if (!_versions.WouldDiscard || ReferenceEquals(_confirmOldest, action))
        {
            _confirmOldest = null;
            return true;
        }

        _confirmOldest = action;
        Feedback.Text = "The oldest image is unsaved. Repeat this action to replace it, or go back and save it first.";
        return false;
    }

    private Task OpenFileAsync() => _client is not { } client || !Room(OpenButton) ? Task.CompletedTask :
        WorkAsync("Opening on this PC…", async token =>
        {
            ImageCanvasBody? next = await EditorFiles.OpenAsync(XamlRoot, client, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (next is not null)
            {
                _versions.Add(next, generated: false);
                Present();
            }

            return string.Empty;
        });

    private Task RenderAsync()
    {
        if (_client is not { } client || !_dialog.IsPrimaryButtonEnabled || !Room(_dialog))
        {
            return Task.CompletedTask;
        }

        _ = ValidPort(out int port);
        ImageRenderBody request = _versions.Request(Cloud, Prompt.Text, SizeOfRequest(), port, Model.Text, Consent.IsChecked == true);
        Consent.IsChecked = false;
        return WorkAsync(Cloud ? "Waiting for OpenAI…" : "Waiting for local WebUI…", async token =>
        {
            ImageCanvasBody next = await client.RenderAsync(request, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            _versions.Add(next, generated: true);
            Present();
            return _attach is null ? "Image ready. Save a copy or describe your next edit." : "Image ready. Save it, attach it to your draft or describe your next edit.";
        });
    }

    private Task SaveAsync() => _versions.Current is not { } image ? Task.CompletedTask :
        WorkAsync("Choose where to save…", async token =>
        {
            if (!await EditorFiles.SaveAsync(XamlRoot, image, token).ConfigureAwait(true))
            {
                return string.Empty;
            }

            _versions.Save();
            return "Saved as a PNG.";
        });

    private Task AttachAsync() => _versions.Current is not { } image || _attach is not { } attach ? Task.CompletedTask :
        WorkAsync("Adding a copy to the draft…", async token =>
        {
            bool added = await attach(image, token).ConfigureAwait(true);
            return added ? "Attached to the draft. Close Images to review it before sending." : "Check that the chat is still open and has room for another image.";
        });

    private async Task WorkAsync(string progress, Func<CancellationToken, Task<string>> action)
    {
        if (Busy || _leaving)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _operation = stop;
        _confirmOldest = null;
        _confirmClose = false;
        Buttons();
        Feedback.Text = progress;
        try
        {
            Feedback.Text = await action(stop.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            Feedback.Text = "Stopped waiting. A request already sent may still finish at the provider.";
        }
        catch (HostCallException refused)
        {
            Feedback.Text = ImageEditorClient.Explain(refused);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            Feedback.Text = error is IOException ? error.Message : "The operation could not finish. Check the file or connection and try again.";
        }
        finally
        {
            _operation = null;
            if (!_leaving)
            {
                Buttons();
            }
        }
    }

    private void Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (_leaving)
        {
            return;
        }

        if (_operation is { } pending)
        {
            args.Cancel = true;
            pending.Cancel();
        }
        else if (_versions.Unsaved && !_confirmClose)
        {
            args.Cancel = true;
            _confirmOldest = null;
            _confirmClose = true;
            Feedback.Text = "Some generated images are unsaved. Save them first, or close again to discard them.";
        }
    }

    private void Leave()
    {
        _leaving = true;
        _operation?.Cancel();
        if (_dialog.Content is not null)
        {
            _dialog.Hide();
        }
    }
}
