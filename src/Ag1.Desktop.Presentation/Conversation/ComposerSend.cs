namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A message from the composer (the owner, 2026-12-13): its bubble is in the chat in the same UI turn as the send, before the model on this
/// PC is checked or started and before the Host is asked; then, once the model can answer, it goes to the Host. A model that cannot start
/// takes the bubble back, and so does a Host that does not take the message; the Host's own record of it takes the bubble's place.
/// Plain owner text can steer a running turn. The explicit queue, files, plans and goals wait for another turn.
/// </summary>
public static class ComposerSend
{
    /// <summary>
    /// Shows <paramref name="prompt"/> at once, awaits <paramref name="ready"/> and sends it as a turn of <paramref name="conversation"/>;
    /// false when the model could not start or the Host did not take it, so that its words can be given back to the composer.
    /// </summary>
    public static async Task<bool> SendAsync(ConversationViewModel conversation, string prompt, Func<Task<bool>> ready, bool plan, IReadOnlyList<string>? files, Goals.GoalRequest? goal, bool queue = false, Contracts.Model.ImageTool? images = null, bool imageAttached = false)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(prompt);
        conversation.Update.Clear();
        string text = prompt.Trim();
        if (!queue && !plan && goal is null && files is not { Count: > 0 } && conversation.IsRunning
            && conversation.Transcript.Open is { } turn && conversation.Update.CanSend(text))
        {
            // Capture the destination before any await. The running model is already loaded.
            return await conversation.Update.SendAsync(turn.TurnId, text).ConfigureAwait(true);
        }

        if (images is not null && !queue && !plan && goal is null && files is not { Count: > 0 }
            && conversation.Turns is [.., { Outcome: Contracts.Events.TurnOutcome.EndTurn, GoalTurn: null, UnderGoal: not true, Answers: [.., { Images: { } pictures }] }])
        {
            // Bind an edit to the picture visible when Send was pressed, before starting a local chat server.
            images = images with { Source = Contracts.Ipc.ChatImageSource.From(pictures) };
        }

        bool shown = !plan && goal is null && conversation.Pend(prompt);
        if (!await ready().ConfigureAwait(true))
        {
            if (shown)
            {
                conversation.Transcript.Pending.Withdraw(prompt.Trim());
            }

            return false;
        }

        return await conversation.SendAsync(prompt, plan, files, goal, images: queue || files is { Count: > 0 } && !imageAttached ? null : images).ConfigureAwait(true);
    }
}
