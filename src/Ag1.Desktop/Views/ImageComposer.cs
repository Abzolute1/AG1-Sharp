using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Ag1.Desktop.Views;

/// <summary>One message field and one toolbar. The optional area selector is only shown for a picture the owner opens.</summary>
internal sealed class ImageComposer
{
    private readonly Grid _details;
    private string _hint = string.Empty;
    private double _inputMax;

    public ImageComposer(TextBox input, Grid details, Border card)
    {
        (Input, _details) = (input, details);
        Input.TextChanged += (_, _) => Editor?.PromptChanged();
        Input.Paste += (_, args) =>
        {
            if (Editor is { } editor && Clipboard.GetContent() is { } data && HasImage(data))
            {
                args.Handled = true;
                Faults.Run(() => editor.ImportAsync(data));
            }
        };
        card.AllowDrop = true;
        card.DragOver += (_, args) =>
        {
            if (Editor is not null && HasImage(args.DataView))
            {
                args.Handled = true;
                args.AcceptedOperation = Input.IsReadOnly ? DataPackageOperation.None : DataPackageOperation.Copy;
                args.DragUIOverride.Caption = "Open an image to edit";
            }
        };
        card.Drop += (_, args) =>
        {
            if (Editor is { } editor && HasImage(args.DataView))
            {
                args.Handled = true;
                DataPackageView data = args.DataView;
                var hold = args.GetDeferral();
                Faults.Run(async () =>
                {
                    try
                    {
                        await editor.ImportAsync(data).ConfigureAwait(true);
                    }
                    finally
                    {
                        hold.Complete();
                    }
                });
            }
        };
        Input.RegisterPropertyChangedCallback(TextBox.PlaceholderTextProperty, (_, _) =>
        {
            if (Editor is { } editor && !string.Equals(Input.PlaceholderText, editor.Hint, StringComparison.Ordinal))
            {
                _hint = Input.PlaceholderText;
                Input.PlaceholderText = editor.Hint;
            }
        });
    }

    private static bool HasImage(DataPackageView data) => data.Contains(StandardDataFormats.StorageItems)
        || data.Contains("PNG") || data.Contains(StandardDataFormats.Bitmap);

    public TextBox Input { get; }
    public ImageEditorView? Editor { get; private set; }
    public Action? OnChange { get; set; }
    public Action? Activity { get; set; }
    public Func<ImageEditorView, CancellationToken, Task<ConversationViewModel?>>? Chat { get; set; }
    public Func<ImageCanvasBody, CancellationToken, Task<bool>>? Attach { get; set; }

    public ImageEditorView Begin(ShellViewModel shell, DisplayPreferences preferences, bool cloud = false)
    {
        if (Editor is null)
        {
            Show(new ImageEditorView(shell, preferences, cloud));
        }
        else if (!Editor.Busy && Editor.Cloud != cloud)
        {
            Editor.SelectModel(cloud);
            OnChange?.Invoke();
        }

        Input.Focus(FocusState.Programmatic);
        return Editor!;
    }

    public void Show(ImageEditorView editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (Editor is not null)
        {
            throw new InvalidOperationException("There is already an image draft in this chat.");
        }

        _hint = Input.PlaceholderText;
        _inputMax = Input.MaxHeight;
        Editor = editor;
        _details.Children.Add(editor);
        editor.Connect(this);
        OnChange?.Invoke();
    }

    public void Hide()
    {
        if (Editor is not { } editor)
        {
            return;
        }

        Editor = null;
        editor.Disconnect();
        _details.Children.Remove(editor);
        Input.IsReadOnly = false;
        Input.PlaceholderText = _hint;
        Input.MaxHeight = _inputMax;
        AutomationProperties.SetName(Input, "Message");
        OnChange?.Invoke();
    }

    public bool HandleEscape(KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape || Editor is not { } editor)
        {
            return false;
        }

        args.Handled = true;
        editor.Escape();
        return true;
    }
}
