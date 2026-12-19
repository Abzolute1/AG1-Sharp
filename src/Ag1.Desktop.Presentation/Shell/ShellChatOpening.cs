using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The start's chat, through the shell (<see cref="IChatOpening"/>): opened as New session opens one, a blank chat again when there is one,
/// and its first message sent by its conversation once the shell has opened it, as a message from the composer is: its bubble is in the
/// chat as the shell opens it (2026-12-13), before the Host is asked to take it. With no folder given,
/// <paramref name="defaultFolder"/> names the one New session would use (the folder chosen for new sessions), or none.
/// </summary>
public sealed class ShellChatOpening(IChatShell shell, Func<CancellationToken, Task<string?>> defaultFolder, Func<Contracts.Model.ImageTool?>? images = null) : IChatOpening
{
    /// <inheritdoc />
    public async Task<(string? SessionId, string? Notice)> OpenAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        string? folder = workspaceId ?? await defaultFolder(cancellationToken).ConfigureAwait(false);
        string? id = await shell.NewSessionAsync(folder, cancellationToken).ConfigureAwait(false);
        return (id, id is null ? shell.Notice : null);
    }

    /// <summary>Open the chosen chat before an image send. Only the image request may create an owner bubble.</summary>
    public async Task<ConversationViewModel?> OpenForImageAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        (string? session, _) = await OpenAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return session is null ? null : await ConversationOfAsync(session, null, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> SendAsync(string sessionId, string text, CancellationToken cancellationToken, string? picture = null) =>
        await ConversationOfAsync(sessionId, text, cancellationToken).ConfigureAwait(false) is { } conversation
        && await conversation.SendAsync(text, attachments: picture is null ? null : [picture], images: images?.Invoke()).ConfigureAwait(false);

    /// <summary>
    /// The conversation of <paramref name="sessionId"/> once the shell has opened it, showing <paramref name="text"/> as the owner's bubble
    /// when the shell's change on the UI thread opened it; null when another session is opened first.
    /// </summary>
    private async Task<ConversationViewModel?> ConversationOfAsync(string sessionId, string? text, CancellationToken cancellationToken)
    {
        var opened = new TaskCompletionSource<ConversationViewModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, PropertyChangedEventArgs args)
        {
            if (shell.Conversation is { } conversation && string.Equals(conversation.SessionId, sessionId, StringComparison.Ordinal))
            {
                // Raised by the shell, on the UI thread: the chat opens with the message in it.
                _ = sender is not null && !opened.Task.IsCompleted && text is not null && conversation.Pend(text);
                opened.TrySetResult(conversation);
            }
            else if (string.Equals(args.PropertyName, nameof(IChatShell.SelectedSession), StringComparison.Ordinal) && !string.Equals(shell.SelectedSession?.SessionId, sessionId, StringComparison.Ordinal))
            {
                opened.TrySetResult(null);
            }
        }

        shell.PropertyChanged += Check;
        try
        {
            Check(null, new PropertyChangedEventArgs(nameof(IChatShell.SelectedSession)));
            return await opened.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            shell.PropertyChanged -= Check;
            opened.TrySetResult(null);
        }
    }
}
