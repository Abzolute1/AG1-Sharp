namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A message from the composer (the owner, 2026-12-13): its bubble is in the chat in the same UI turn as the send, before the model on this
/// PC is checked or started and before the Host is asked; then, once the model can answer, it goes to the Host. A model that cannot start
/// takes the bubble back, and so does a Host that does not take the message; the Host's own record of it takes the bubble's place.
/// A message that would wait behind a running turn shows in the queue as before, and a plan or a goal as before.
/// </summary>
public static class ComposerSend
{
    /// <summary>
    /// Shows <paramref name="prompt"/> at once, awaits <paramref name="ready"/> and sends it as a turn of <paramref name="conversation"/>;
    /// false when the model could not start or the Host did not take it, so that its words can be given back to the composer.
    /// </summary>
    public static async Task<bool> SendAsync(ConversationViewModel conversation, string prompt, Func<Task<bool>> ready, bool plan, IReadOnlyList<string>? files, Goals.GoalRequest? goal)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(ready);
        bool shown = !plan && goal is null && conversation.Pend(prompt);
        if (!await ready().ConfigureAwait(true))
        {
            if (shown)
            {
                conversation.Transcript.Pending.Withdraw(prompt.Trim());
            }

            return false;
        }

        return await conversation.SendAsync(prompt, plan, files, goal).ConfigureAwait(true);
    }
}
