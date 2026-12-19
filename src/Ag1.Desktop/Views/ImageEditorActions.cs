using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Views;

/// <summary>Owns a single in-flight operation and its draft as the composer moves into a chat.</summary>
internal sealed class ImageEditorActions(ImageEditorView view, ImageVersions versions)
{
    private ShellViewModel? _shell;
    private CancellationTokenSource? _operation;
    private object? _confirmOldest;
    private bool _confirmClose;
    private bool _busyDrawing;
    private string? _restore;

    internal bool HasRecovery => _restore is not null;
    internal bool Busy => _operation is not null;
    internal bool Drawing => _busyDrawing;
    internal bool CanStop => _operation is { IsCancellationRequested: false };
    private readonly object _pick = new();
    private readonly object _send = new();

    internal void Bind(ShellViewModel shell) => _shell = shell;

    internal void ResetConfirmations()
    {
        _confirmOldest = null;
        _confirmClose = false;
    }

    internal void Cancel() => _operation?.Cancel();

    internal void Leave()
    {
        if (Busy)
        {
            return;
        }

        if (versions.Unsaved && !_confirmClose)
        {
            _confirmOldest = null;
            _confirmClose = true;
            view.Say("An image could not be saved to chat. Save a copy first, or close again to discard it.");
            return;
        }

        if (view.Slot is { } slot)
        {
            slot.Hide();
            slot.Input.Focus(FocusState.Programmatic);
        }
    }

    private bool Room(object action)
    {
        _confirmClose = false;
        if (!versions.WouldDiscard || ReferenceEquals(_confirmOldest, action))
        {
            _confirmOldest = null;
            return true;
        }

        _confirmOldest = action;
        view.Say("The oldest image is unsaved. Repeat this action to replace it, or go back and save it first.");
        return false;
    }

    internal Task OpenFileAsync() => LoadAsync(_pick, (client, token) => EditorFiles.OpenAsync(view.XamlRoot, client, token));

    internal Task<bool> LoadPathAsync(string path) => LoadAsync(path, (client, token) => EditorFiles.LoadAsync(path, client, token));

    internal Task EditAsync(ShownImage picture) => LoadAsync(picture, async (client, token) =>
    {
        if (await picture.ReadAsync(1, withFile: true, token).ConfigureAwait(true) is not { File: { } file })
        {
            throw new IOException("This image is unavailable. Reopen the chat and try again.");
        }

        token.ThrowIfCancellationRequested();
        return await client.OpenAsync(Convert.FromBase64String(file), token).ConfigureAwait(true);
    });

    internal Task ImportAsync(Windows.ApplicationModel.DataTransfer.DataPackageView data) =>
        LoadAsync(view, (client, token) => EditorFiles.ImportAsync(data, client, token));

    private async Task<bool> LoadAsync(object source, Func<ImageEditorClient, CancellationToken, Task<ImageCanvasBody?>> load)
    {
        if (Busy || _shell?.OpenImageEditor() is not { } client || !Room(source))
        {
            return false;
        }

        bool opened = false;
        await WorkAsync("Opening on this PC…", async token =>
        {
            ImageCanvasBody? next = await load(client, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (next is not null)
            {
                versions.Add(next, generated: false);
                view.ShowImage();
                opened = true;
            }

            return string.Empty;
        }).ConfigureAwait(true);
        return opened;
    }

    internal Task RenderAsync()
    {
        if (Busy || view.Slot?.Chat is not { } open || !Room(_send))
        {
            return Task.CompletedTask;
        }

        string typed = view.Prompt;
        ImageRenderBody request = view.TakeRequest(typed);
        _busyDrawing = true;
        // The transcript owns the one live line. Keep the message field and Stop in the ordinary toolbar.
        return WorkAsync(string.Empty, async token =>
        {
            ConversationViewModel? conversation = await open(view, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (conversation is null || !ReferenceEquals(_shell?.Conversation, conversation) || view.Slot is null)
            {
                return "The chat changed before the request could start. Nothing was sent.";
            }

            _restore = typed;
            view.Slot.Input.Text = string.Empty;
            ImageCanvasBody next = await conversation.RenderImageAsync(request, token, resumePicture: versions.Count == 0).ConfigureAwait(true);
            _restore = null;
            versions.Add(next, generated: next.SavedTurn is null);
            view.ShowImage(saved: next.SavedTurn is not null);
            return next.SavedTurn is null ? "Image ready, but it could not be added to chat. Save a copy before leaving." : string.Empty;
        });
    }

    internal void RestoreDraft()
    {
        if (!Busy && _restore is { } typed && view.Slot is { } slot && slot.Input.Text.Length == 0)
        {
            _restore = null;
            slot.Input.Text = typed;
            slot.Input.SelectionStart = typed.Length;
        }
    }

    internal Task SaveAsync() => versions.Current is not { } image ? Task.CompletedTask :
        WorkAsync("Choose where to save…", async token =>
        {
            if (!await EditorFiles.SaveAsync(view.XamlRoot, image, token).ConfigureAwait(true))
            {
                return string.Empty;
            }

            versions.Save();
            return "Saved as a PNG.";
        });

    internal async Task AttachAsync()
    {
        if (versions.Current is not { } image || view.Slot is not { Attach: { } attach } original)
        {
            return;
        }

        bool attached = false;
        await WorkAsync("Adding a copy to the draft…", async token =>
        {
            attached = await attach(image, token).ConfigureAwait(true);
            if (!attached)
            {
                return "Check that the chat is still open and has room for another image.";
            }

            return versions.Unsaved ? "Attached. Save a copy before changing the model." : string.Empty;
        }).ConfigureAwait(true);

        // The operation must finish first. Leave ignores all switches while the draft is busy.
        if (attached && !versions.Unsaved && ReferenceEquals(original, view.Slot))
        {
            Leave();
        }
    }

    private async Task WorkAsync(string progress, Func<CancellationToken, Task<string>> action)
    {
        if (Busy || view.Slot is null)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _operation = stop;
        ResetConfirmations();
        view.Say(progress);
        string result = string.Empty;
        try
        {
            result = await action(stop.Token).ConfigureAwait(true);
        }
        catch (Exception failure) when (failure is OperationCanceledException || (stop.IsCancellationRequested && failure is HostCallException or IOException))
        {
            // Stop can win on either side of the pipe. Keep the same recovery advice in both cases.
            result = _busyDrawing ? "Stopped. A request already sent may still finish at the provider." : string.Empty;
        }
        catch (HostCallException refused)
        {
            result = ImageEditorClient.Explain(refused);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or COMException or ArgumentException or FormatException)
        {
            result = error is IOException or InvalidOperationException ? error.Message : "Could not finish. Check the file or connection.";
        }
        finally
        {
            _operation = null;
            _busyDrawing = false;
            RestoreDraft();
            view.Say(result);
            view.FocusInput();
        }
    }
}
