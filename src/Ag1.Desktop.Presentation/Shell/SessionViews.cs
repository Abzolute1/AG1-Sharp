using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>The open session's two views, as the shell lets them go and reads the new one's conversation; they hold no state here.</summary>
internal static class SessionViews
{
    /// <summary>Lets <paramref name="conversation"/> and <paramref name="pane"/> go, without waiting for them.</summary>
    public static void Release(ConversationViewModel? conversation, TaskPane.TaskViewModel? pane)
    {
        if (conversation is not null)
        {
            _ = conversation.DisposeAsync().AsTask();
        }

        if (pane is not null)
        {
            _ = pane.DisposeAsync().AsTask();
        }
    }

    /// <summary>
    /// Gives a new <paramref name="conversation"/> the shell's shared thinking fold, and its mockup cards the session's board of mockups
    /// (2026-12-10): a card's Show brings the board forward at its version.
    /// </summary>
    public static void Prepare(ConversationViewModel conversation, ThinkingFold thoughts, Preview.MockupDesk mockups, CancellationToken life)
    {
        conversation.Transcript.Thoughts = thoughts;
        conversation.Transcript.Results?.ShowMockup = mockups.ShowFor(conversation.SessionId, life);
    }

    /// <summary>
    /// Gives the preview's strip of tabs (2026-12-13) what <paramref name="conversation"/> reads of its turns: the pages its record says it
    /// opened. The turns change on the UI thread.
    /// </summary>
    public static void Follow(ConversationViewModel conversation, Preview.PreviewTabs tabs)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(tabs);
        conversation.Turns.CollectionChanged += (_, _) => tabs.Read(conversation.SessionId, conversation.Turns);
    }

    /// <summary>Reads <paramref name="conversation"/>, then runs <paramref name="read"/>; nothing when the connection or the window ended first.</summary>
    public static async Task LoadAsync(ConversationViewModel conversation, Action? read, CancellationToken life)
    {
        try
        {
            await conversation.LoadAsync(life).ConfigureAwait(false);
            read?.Invoke();
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException or HostCallException)
        {
            // The connection ended or the window closed; the shell shows which.
        }
    }
}
