using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Views;

internal sealed partial class ImageEditorView
{
    internal void Open() => Faults.Run(OpenFileAsync);

    internal void Send()
    {
        if (Busy || string.IsNullOrWhiteSpace(Prompt))
        {
            return;
        }

        if (Bar.SendButton.IsEnabled)
        {
            Faults.Run(RenderAsync);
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
            Leave();
        }
    }

    internal void Cancel() => _operation?.Cancel();

    private void Leave()
    {
        if (_versions.Unsaved && !_confirmClose)
        {
            _confirmOldest = null;
            _confirmClose = true;
            Say("An image could not be saved to chat. Save a copy first, or close again to discard it.");
            return;
        }

        if (_slot is { } slot)
        {
            slot.Hide();
            slot.Input.Focus(FocusState.Programmatic);
        }
    }

    private bool Room(object action)
    {
        _confirmClose = false;
        if (!_versions.WouldDiscard || ReferenceEquals(_confirmOldest, action))
        {
            _confirmOldest = null;
            return true;
        }

        _confirmOldest = action;
        Say("The oldest image is unsaved. Repeat this action to replace it, or go back and save it first.");
        return false;
    }

    private Task OpenFileAsync() => _shell?.OpenImageEditor() is not { } client || !Room(Bar.OpenButton) ? Task.CompletedTask :
        WorkAsync("Opening on this PC…", async token =>
        {
            ImageCanvasBody? next = await EditorFiles.OpenAsync(Bar.XamlRoot, client, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (next is not null)
            {
                _versions.Add(next, generated: false);
                Settings.Visibility = Visibility.Collapsed;
                Present();
            }

            return string.Empty;
        });

    private Task RenderAsync()
    {
        if (Busy || _slot?.Chat is not { } open || !Room(Bar.SendButton))
        {
            return Task.CompletedTask;
        }

        string typed = Prompt;
        _ = ValidPort(out int port);
        ImageRenderBody request = _versions.Request(Cloud, typed, SizeOfRequest(), port, Model.Text, Consent.IsChecked == true);
        Consent.IsChecked = false;
        Settings.Visibility = Painting.Visibility = Visibility.Collapsed;
        _busyDrawing = true;
        return WorkAsync(request.Source is null ? "Creating image…" : "Editing image…", async token =>
        {
            ConversationViewModel? conversation = await open(this, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (conversation is null || !ReferenceEquals(_shell?.Conversation, conversation) || _slot is null)
            {
                return "The chat changed before the request could start. Nothing was sent.";
            }

            _restore = typed;
            _slot.Input.Text = string.Empty;
            ImageCanvasBody next = await conversation.RenderImageAsync(request, token).ConfigureAwait(true);
            _restore = null;
            if (request.Port is { } used && _preferences is { } preferences)
            {
                preferences.ImagePort = used;
            }

            _versions.Add(next, generated: next.SavedTurn is null);
            Present();
            return next.SavedTurn is null ? "Image ready, but it could not be added to chat. Save a copy before leaving." : string.Empty;
        });
    }

    private void RestoreDraft()
    {
        if (!Busy && _restore is { } typed && _slot is { } slot && slot.Input.Text.Length == 0)
        {
            _restore = null;
            slot.Input.Text = typed;
            slot.Input.SelectionStart = typed.Length;
        }
    }

    private Task SaveAsync() => _versions.Current is not { } image ? Task.CompletedTask :
        WorkAsync("Choose where to save…", async token =>
        {
            if (!await EditorFiles.SaveAsync(Bar.XamlRoot, image, token).ConfigureAwait(true))
            {
                return string.Empty;
            }

            _versions.Save();
            return "Saved as a PNG.";
        });

    private Task AttachAsync() => _versions.Current is not { } image || _slot?.Attach is not { } attach ? Task.CompletedTask :
        WorkAsync("Adding a copy to the draft…", async token =>
        {
            if (!await attach(image, token).ConfigureAwait(true))
            {
                return "Check that the chat is still open and has room for another image.";
            }

            if (_versions.Unsaved)
            {
                return "Attached. Save your unsaved image before leaving image mode.";
            }

            Leave();
            return string.Empty;
        });

    private void Say(string text)
    {
        Feedback.Text = text;
        Status.Visibility = Visible(text.Length > 0);
        Buttons();
        if (text.Length > 0)
        {
            Status.StartBringIntoView();
        }
    }

    private async Task WorkAsync(string progress, Func<CancellationToken, Task<string>> action)
    {
        if (Busy || _slot is null)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _operation = stop;
        _confirmOldest = null;
        _confirmClose = false;
        Say(progress);
        string result = string.Empty;
        try
        {
            result = await action(stop.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            result = _busyDrawing ? "Stopped. A request already sent may still finish at the provider." : string.Empty;
        }
        catch (HostCallException refused)
        {
            result = ImageEditorClient.Explain(refused);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            result = error is IOException or InvalidOperationException ? error.Message : "Could not finish. Check the file or connection.";
        }
        finally
        {
            _operation = null;
            _busyDrawing = false;
            RestoreDraft();
            Say(result);
            FocusInput();
        }
    }
}
