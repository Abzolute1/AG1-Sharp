using System.Collections.ObjectModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The follow-ups the user queued while a turn ran (Session-v11: "Reply, or queue a follow-up with Ctrl+Enter"): each is sent, in
/// order, as soon as the turn before it ends; one can be taken back before it is sent. They live in this window only: the Host
/// holds no queue, so a follow-up not yet sent is not sent when the window closes.
/// </summary>
public sealed class FollowUps
{
    /// <summary>The follow-ups waiting, oldest first.</summary>
    public ObservableCollection<QueuedPrompt> Items { get; } = [];

    /// <summary>Whether any follow-up waits.</summary>
    public bool HasAny => Items.Count > 0;

    /// <summary>Queues <paramref name="prompt"/>, trimmed, with the files attached to it or the goal it starts; an empty one is ignored.</summary>
    public void Add(string prompt, bool planFirst, IReadOnlyList<string>? attachments = null, Goals.GoalRequest? goal = null)
    {
        string text = prompt?.Trim() ?? string.Empty;
        if (text.Length > 0)
        {
            Items.Add(new QueuedPrompt(text, planFirst, attachments, goal));
        }
    }

    /// <summary>Takes <paramref name="item"/> back before it is sent.</summary>
    public void Remove(QueuedPrompt item) => Items.Remove(item);

    /// <summary>The next follow-up, taken off the queue; null when none waits.</summary>
    public QueuedPrompt? TakeNext()
    {
        if (Items.Count == 0)
        {
            return null;
        }

        QueuedPrompt next = Items[0];
        Items.RemoveAt(0);
        return next;
    }
}
