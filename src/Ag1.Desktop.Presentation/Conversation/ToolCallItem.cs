namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One tool call of an answer, as <c>conversation.read</c> gave it (plan revision 74, C17): what it acted on, what became
/// of it, and the arguments the model sent. Nothing here is the desktop's own.
/// </summary>
/// <param name="TurnId">The turn it belongs to.</param>
/// <param name="CallId">The model's id for the call.</param>
/// <param name="Tool">The tool the model named.</param>
/// <param name="Summary">The argument that says most, or empty.</param>
/// <param name="Arguments">The arguments as the model wrote them.</param>
/// <param name="Outcome">The Host's outcome: done, failed, denied, cancelled, refused, running or notRun.</param>
/// <param name="Detail">The Host's reason when it did not succeed, or null.</param>
/// <param name="Level">What the call amounted to, as the Host derived it (C22); null from a Host before it.</param>
/// <param name="Sources">The web pages a web call drew on, with their sites' icons (C21); null for any other call.</param>
public sealed record ToolCallItem(string TurnId, string CallId, string Tool, string Summary, string Arguments, string Outcome, string? Detail, IReadOnlyList<SourceItem>? Sources = null, string? Level = null)
{
    /// <summary>The pictures its result holds, as an MCP tool's image content (images out of 2026-12-05, D-P8-111); null for none.</summary>
    public IReadOnlyList<Ag1.Contracts.Ipc.ConversationImageBody>? Images { get; init; }

    /// <summary>What the call did, or is doing.</summary>
    public string Line => IsRunning ? ToolPhrases.Running(Tool, Summary) : ToolPhrases.Done(Tool, Summary);

    /// <summary>Whether it ended without succeeding.</summary>
    public bool IsProblem => Outcome is "failed" or "denied" or "cancelled" or "refused" or "notRun";

    /// <summary>Whether it is still running.</summary>
    public bool IsRunning => string.Equals(Outcome, "running", StringComparison.Ordinal);

    /// <summary>What happened instead of success, in words, with the Host's reason.</summary>
    public string ProblemLine => Outcome switch
    {
        "failed" => Reasoned("Failed"),
        "denied" => Reasoned("Not allowed"),
        "cancelled" => Reasoned("Stopped"),
        "refused" => Reasoned("Not run: the tool did not accept these arguments"),
        "notRun" => "Not run: the turn ended first",
        _ => string.Empty,
    };

    /// <summary>The automation id of the call's row.</summary>
    public string AutomationId => $"conversation.call.{TurnId}.{CallId}";

    /// <summary>The row's accessible name: what it did and, when it did not succeed, why.</summary>
    public string AccessibleName => HasNote ? $"{Line}. {KindWord}: {NoteLine}" : Line;

    /// <summary>
    /// What the call amounted to (C22): the Host's level, or for a Host before it the level its outcome gives; empty while
    /// it runs.
    /// </summary>
    public string Kind => Level ?? Outcome switch
    {
        "done" => "complete",
        "failed" or "refused" => "failed",
        "denied" => "attention",
        "cancelled" or "notRun" => "notice",
        _ => string.Empty,
    };

    /// <summary>The level in words, for the row's mark and a screen reader; empty for a call that is complete or running.</summary>
    public string KindWord => Kind switch
    {
        "notice" => "Notice",
        "unavailable" => "Unavailable",
        "attention" => "Needs attention",
        "failed" => "Failed",
        _ => string.Empty,
    };

    /// <summary>What the row says under itself: a problem's reason, or the note of a call that found nothing or could not search.</summary>
    public string NoteLine => IsProblem ? ProblemLine : Kind is "notice" or "unavailable" && FailureWords.Detail(Detail) is { Length: > 0 } note ? note : string.Empty;

    /// <summary>Whether the row has a line under it.</summary>
    public bool HasNote => NoteLine.Length > 0;

    /// <summary>The web pages the call drew on (C21); none for another call.</summary>
    public IReadOnlyList<SourceItem> SourceItems => Sources ?? [];

    private string Reasoned(string what) => FailureWords.Detail(Detail) is { Length: > 0 } reason ? $"{what}: {reason}" : what;
}
