namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>A follow-up waiting for the running turn to end.</summary>
/// <param name="Text">What will be sent.</param>
/// <param name="PlanFirst">Whether it starts a plan-first goal instead of a turn.</param>
/// <param name="Attachments">The files attached to it, as <c>prompt.send</c> names them; null for none.</param>
/// <param name="Goal">The goal it starts, with its criteria and budgets (row D-P8-87); null when it is a message or a plan.</param>
public sealed record QueuedPrompt(string Text, bool PlanFirst, IReadOnlyList<string>? Attachments = null, Goals.GoalRequest? Goal = null)
{
    /// <summary>The Host refused this follow-up. Later ones wait until the owner retries or removes it.</summary>
    public bool Held { get; init; }

    /// <summary>What the row says about delivery.</summary>
    public string Status => Held ? "Not sent" : "Queued";

    /// <summary>What the strip above the composer shows: the first line, cut to fit.</summary>
    public string Shown => (Text.ReplaceLineEndings(" ") is { Length: > 90 } line ? line[..89] + "…" : Text.ReplaceLineEndings(" "))
        + (Attachments is { Count: > 0 } files ? (files.Count == 1 ? " · with 1 file" : " · with " + files.Count.ToString(System.Globalization.CultureInfo.CurrentCulture) + " files") : string.Empty);
}
