using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Ag1.Desktop.Views;

/// <summary>One message field. Its toolbar can be switched without replacing the field or touching its text.</summary>
internal sealed class ImageComposer
{
    private readonly Grid _details;
    private readonly Grid _actions;
    private readonly Grid _messages;
    private string _hint = string.Empty;
    private double _inputMax;

    public ImageComposer(TextBox input, Grid messages, Grid details, Grid actions)
    {
        (Input, _messages, _details, _actions) = (input, messages, details, actions);
        Input.TextChanged += (_, _) => Editor?.PromptChanged();
        Input.RegisterPropertyChangedCallback(TextBox.PlaceholderTextProperty, (_, _) =>
        {
            if (Editor is { } editor && !string.Equals(Input.PlaceholderText, editor.Hint, StringComparison.Ordinal))
            {
                _hint = Input.PlaceholderText;
                Input.PlaceholderText = editor.Hint;
            }
        });
    }

    public TextBox Input { get; }
    public ImageEditorView? Editor { get; private set; }
    public Action? OnChange { get; set; }
    public Func<ImageEditorView, CancellationToken, Task<ConversationViewModel?>>? Chat { get; set; }
    public Func<ImageCanvasBody, CancellationToken, Task<bool>>? Attach { get; set; }

    public ImageEditorView Begin(ShellViewModel shell, DisplayPreferences preferences)
    {
        if (Editor is null)
        {
            Show(new ImageEditorView(shell, preferences));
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
        _messages.Visibility = Visibility.Collapsed;
        _details.Children.Add(editor);
        _actions.Children.Add(editor.Bar);
        AutomationProperties.SetName(Input, "Image description");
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
        _actions.Children.Remove(editor.Bar);
        _details.Children.Remove(editor);
        Input.IsReadOnly = false;
        Input.PlaceholderText = _hint;
        Input.MaxHeight = _inputMax;
        AutomationProperties.SetName(Input, "Message");
        _messages.Visibility = Visibility.Visible;
        OnChange?.Invoke();
    }

    public bool Handle(KeyRoutedEventArgs args, bool shift)
    {
        if (Editor is not { } editor || args.Key != VirtualKey.Escape && (args.Key != VirtualKey.Enter || shift))
        {
            return false;
        }

        args.Handled = true;
        if (args.Key == VirtualKey.Escape)
        {
            editor.Escape();
        }
        else
        {
            editor.Send();
        }

        return true;
    }
}
