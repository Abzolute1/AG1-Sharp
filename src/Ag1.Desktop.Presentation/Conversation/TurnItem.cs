using Ag1.Contracts.Events;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One turn of a session, as <c>conversation.read</c> gave it (plan revision 73, C13): the user's message, the model's
/// answers, and how it ended. A turn without an end is still open.
/// </summary>
/// <param name="TurnId">The turn's id, as the Host formats it.</param>
/// <param name="Seq">The sequence number of its <c>turn.started</c>.</param>
/// <param name="Prompt">The user's message.</param>
/// <param name="PromptTruncated">Whether the Host cut the message.</param>
/// <param name="Answers">The model's answers.</param>
/// <param name="Outcome">How it ended; null while it is open.</param>
/// <param name="EndedSeq">The sequence number of its <c>turn.ended</c>; null while it is open.</param>
/// <param name="ElapsedMs">From its start to its end by the journal's times (C22); null while it runs.</param>
/// <param name="Changes">The files it changed (C26); null when it changed none.</param>
/// <param name="MoreChanges">How many more files it changed than <paramref name="Changes"/> lists.</param>
/// <param name="Commands">How many commands it ran whose changes are not tracked.</param>
public sealed record TurnItem(string TurnId, long Seq, string Prompt, bool PromptTruncated, IReadOnlyList<AnswerItem> Answers, TurnOutcome? Outcome, long? EndedSeq, long? ElapsedMs = null, IReadOnlyList<ChangeRow>? Changes = null, int MoreChanges = 0, int Commands = 0)
{
    /// <summary>When the turn started, by the journal's time (D-P8-65); null from a Host before it. Its running line counts from here.</summary>
    public DateTimeOffset? StartedUtc { get; init; }

    internal Domain.Primitives.Sha256Digest? UploadedImage { get; init; }

    /// <summary>
    /// Which of the goal's turns it is when the harness started it itself (plan revision 171): <see cref="Prompt"/> is then the
    /// harness's words, shown as its quiet line and never as the owner's message. Null for the owner's turns and from a Host before it.
    /// </summary>
    public int? GoalTurn { get; init; }

    /// <summary>
    /// Whether the session had a goal that had not ended when the turn ended (row D-P8-122): a cut at the request limit is then the
    /// goal's, which carries the work on in its next turn or says in its own rows why it waits.
    /// </summary>
    public bool UnderGoal { get; init; }

    /// <summary>The files of the change card, in the order of their first change (C26).</summary>
    public IReadOnlyList<ChangeRow> ChangeRows => Changes ?? [];

    /// <summary>Whether the turn has a change card: it changed a file, or ran a command that can.</summary>
    public bool HasCard => ChangeRows.Count + MoreChanges + Commands > 0;

    /// <summary>The card's one line.</summary>
    public string CardSummary => ChangeText.Summary(ChangeRows, MoreChanges, Commands);

    /// <summary>What the card says of commands whose changes are not tracked.</summary>
    public string CommandsNote => ChangeText.CommandsNote(ChangeRows.Count + MoreChanges, Commands);

    /// <summary>Whether <see cref="CommandsNote"/> shows.</summary>
    public bool HasCommandsNote => Commands > 0;

    /// <summary>What the card says of files beyond those listed.</summary>
    public string MoreNote => ChangeText.MoreNote(MoreChanges);

    /// <summary>Whether <see cref="MoreNote"/> shows.</summary>
    public bool HasMoreNote => MoreChanges > 0;

    /// <summary>The automation id of the change card.</summary>
    public string CardId => $"conversation.changes.{TurnId}";

    /// <summary>Whether the turn is still open.</summary>
    public bool IsOpen => EndedSeq is null;

    /// <summary>
    /// The replies offered for the question that ended the turn, and what the owner did with them (the decision card of 2026-12-10);
    /// null when none were offered and from a Host before it.
    /// </summary>
    public Ag1.Contracts.Ipc.ConversationOfferBody? Offer { get; init; }

    /// <summary>The skills loaded in the turn, each once, in the order first loaded (skills of 2026-12-10); empty when none.</summary>
    public IReadOnlyList<string> Skills { get; init; } = [];

    /// <summary>
    /// What changes when the Host reads the turn again: its end, its number of answers, and whether its offer was answered, the one
    /// thing of a closed turn that changes later. A refresh replaces only an open turn that moved on, or one whose offer was answered.
    /// </summary>
    public (long? EndedSeq, int Answers, string? Offer) Version => (EndedSeq, Answers.Count, Offer?.State);

    /// <summary>The turn's text as the model wrote it, every step's, for its one Copy button (C17).</summary>
    public string CopyText => string.Join("\n\n", Answers.Where(static answer => answer.HasText).Select(static answer => answer.Text));

    /// <summary>Whether the turn has text to copy.</summary>
    public bool HasCopy => CopyText.Length > 0;

    /// <summary>The automation id of the turn's Copy button.</summary>
    public string CopyId => $"conversation.copy.{TurnId}";

    /// <summary>The turn's speed (C17, C18), as <see cref="RateText.Of"/> says it, under a turn with text.</summary>
    public string Rate => HasCopy ? RateText.Of(Answers) : string.Empty;

    /// <summary>A time in words: seconds under a minute, minutes and seconds under an hour, else hours and minutes.</summary>
    public static string Duration(long milliseconds) => Pages.Measures.Duration(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>The line under the answers, from the Host's outcome; empty when the model simply finished.</summary>
    public string OutcomeLine => Outcome switch
    {
        null => "Working…",
        TurnOutcome.EndTurn => string.Empty,
        // Said apart (the live campaign of 2026-12-04): an answer cut off while the model was still thinking shows no text at all.
        TurnOutcome.MaxTokens => HasCopy
            ? "The answer reached the model's output limit and stops here. Send \"continue\" to have it go on."
            : "The model reached its output limit while still thinking, before it answered. Send \"continue\", or ask for a smaller step.",
        TurnOutcome.Refusal => "The model declined to answer.",
        TurnOutcome.Cancelled => "Stopped.",
        // A goal's turn is cut to put the goal before the model again: its next turn's quiet line, or the goal's own state, says the rest (D-P8-122).
        TurnOutcome.RequestLimit => UnderGoal ? string.Empty : RequestLimitLine(Answers.Count == 0 ? 0 : Answers.Max(static answer => answer.Request)),
        TurnOutcome.Failed => "The turn failed.",
        TurnOutcome.Interrupted => "The background service stopped during this turn.",
        _ => Outcome.Value.ToString(),
    };

    /// <summary>
    /// What a turn cut at a request limit outside a goal says (row D-P8-122): only a session with a cap of its own, or a journal from
    /// before plain turns had none, has one.
    /// </summary>
    internal static string RequestLimitLine(int requests) => requests > 0
        ? string.Create(System.Globalization.CultureInfo.CurrentCulture, $"The turn stopped after {requests} model requests. Reply to carry on.")
        : "The turn stopped at its limit of model requests. Reply to carry on.";
}
