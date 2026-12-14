namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A tool call of the open turn, as the Host's <c>turn.tool</c> events report it: running, done or failed. The
/// summary is text from the model, shown as text and never acted on.
/// </summary>
/// <param name="Tool">The tool the model named.</param>
/// <param name="State"><c>started</c>, <c>done</c> or <c>failed</c>.</param>
/// <param name="Summary">The argument that says most about the call.</param>
/// <param name="Sources">The web pages a web call drew on, once it is done (C21); null otherwise.</param>
/// <param name="Description">What a shell call says it is for, in the model's words (<c>turn.tool</c>'s <c>Description</c>); null when it says nothing.</param>
public sealed record LiveToolItem(string Tool, string State, string Summary, IReadOnlyList<SourceItem>? Sources = null, string? Description = null)
{
    /// <summary>The call as one line.</summary>
    public string Line => State switch
    {
        "started" => ToolPhrases.Running(Tool, Summary),
        "failed" => ToolPhrases.Done(Tool, Summary) + " — returned an error",
        _ => ToolPhrases.Done(Tool, Summary),
    };

    /// <summary>Whether it is still running.</summary>
    public bool IsRunning => string.Equals(State, "started", StringComparison.Ordinal);

    /// <summary>Whether the Host reported it failed.</summary>
    public bool IsProblem => string.Equals(State, "failed", StringComparison.Ordinal);

    /// <summary>The web pages the call drew on, once it is done (C21).</summary>
    public IReadOnlyList<SourceItem> SourceItems => Sources ?? [];
}
