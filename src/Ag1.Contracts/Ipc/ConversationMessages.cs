using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>conversation.read</c> (plan revision 73, row D-P6-03; design notes C13): a session's turns,
/// with their words read from the blobs the journal names. Read-only, and open to <c>automation</c>.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="MaxTurns">How many turns at most: 1 to <see cref="ConversationLimits.MaxTurns"/>.</param>
/// <param name="BeforeSeq">Only turns that started before this sequence number; all, when absent.</param>
public sealed record ConversationReadBody(SessionId SessionId, int MaxTurns, long? BeforeSeq = null);

/// <summary>The response of <c>conversation.read</c>.</summary>
/// <param name="Turns">The turns, oldest first.</param>
/// <param name="More">Whether earlier turns exist than those given.</param>
public sealed record ConversationBody(IReadOnlyList<ConversationTurnBody> Turns, bool More);

/// <summary>One turn of a conversation, as the journal and its blobs hold it.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Seq">The sequence number of its <c>turn.started</c>.</param>
/// <param name="Prompt">The user's message.</param>
/// <param name="PromptTruncated">Whether <paramref name="Prompt"/> was cut at <see cref="ConversationLimits.MaxTextLength"/>.</param>
/// <param name="Answers">The model's answers, one per request, in request order.</param>
/// <param name="Outcome">How the turn ended; absent while it is open.</param>
/// <param name="EndedSeq">The sequence number of its <c>turn.ended</c>; absent while it is open.</param>
/// <param name="ElapsedMs">From its <c>turn.started</c> to its <c>turn.ended</c> by the journal's times (C22); absent while it is open.</param>
/// <param name="Changes">
/// The files its calls changed, from their receipts (plan revision 81, C26), at most <see cref="ConversationLimits.MaxChanges"/>
/// in the order of each one's first change; absent when it changed none.
/// </param>
/// <param name="MoreChanges">How many more files it changed than <paramref name="Changes"/> lists; absent when none.</param>
/// <param name="Commands">
/// How many of its calls ran a tool that changes the workspace without naming a file, such as a command (C26): what they
/// changed is not tracked. Absent when none did.
/// </param>
/// <param name="StartedUtc">
/// When its <c>turn.started</c> was written, by the journal's time (D-P8-65): a client counts a running turn's time from it, the same
/// however late it opened the conversation. Absent from a Host before it.
/// </param>
/// <param name="GoalTurn">
/// Present only when the harness started the turn itself to carry the session's goal on (plan revision 171): which of the goal's turns
/// it is, from its <c>turn.started</c>. <paramref name="Prompt"/> is then the harness's statement, not the owner's message. Absent for
/// the owner's turns and from a Host before it.
/// </param>
/// <param name="UnderGoal">
/// True when the session had a goal that had not ended, by the journal, when the turn ended (row D-P8-122): a turn of such a goal cut at
/// its request limit is the goal's to carry on, and the goal's own rows say what comes next. Absent otherwise and from a Host before it.
/// </param>
/// <param name="Offer">
/// The replies offered for the question that ended the turn, and whether and how the owner answered them (the decision card of
/// 2026-12-10); absent when none was offered, and from a Host before it.
/// </param>
/// <param name="Skills">
/// The skills loaded in the turn, each once in the order first loaded, from its <c>skill.loaded</c> events (skills of 2026-12-10): a
/// client marks the turn as reading them. Absent when none was, and from a Host before it.
/// </param>
public sealed record ConversationTurnBody(
    TurnId TurnId,
    long Seq,
    string Prompt,
    bool PromptTruncated,
    IReadOnlyList<ConversationAnswerBody> Answers,
    TurnOutcome? Outcome = null,
    long? EndedSeq = null,
    long? ElapsedMs = null,
    IReadOnlyList<ConversationChangeBody>? Changes = null,
    int? MoreChanges = null,
    int? Commands = null,
    DateTimeOffset? StartedUtc = null,
    int? GoalTurn = null,
    bool? UnderGoal = null,
    ConversationOfferBody? Offer = null,
    IReadOnlyList<string>? Skills = null)
{
    /// <summary>Identifies a single verified upload. Absent for older turns, text-only messages and multiple attachments.</summary>
    public Sha256Digest? UploadedImage { get; init; }
}

/// <summary>
/// The replies the harness offered the owner for the question that ended a turn (the decision card of 2026-12-10), from its
/// <c>offer.made</c>, with what the owner did from its <c>offer.answered</c>. Every word is the model's, but for an offer the harness made by its own rule.
/// </summary>
/// <param name="Question">The question.</param>
/// <param name="Explanation">One or two sentences from the answer that say what the question is about.</param>
/// <param name="Choices">The replies, the recommended one first; each is the exact text a click sends.</param>
/// <param name="State">One of <see cref="OfferStates"/>.</param>
/// <param name="Chosen">The index of the reply chosen, from 0, when <paramref name="State"/> is <see cref="OfferStates.Chosen"/>; absent otherwise.</param>
/// <param name="Origin">
/// <see cref="Events.OfferOrigins.Harness"/> when the harness made the offer by its own rule (plan first, 2026-12-11), and no word of it is
/// the model's; absent for an offer of the model's words.
/// </param>
public sealed record ConversationOfferBody(string Question, string Explanation, IReadOnlyList<string> Choices, string State, int? Chosen = null, string? Origin = null);

/// <summary>What became of an offer (the decision card of 2026-12-10).</summary>
public static class OfferStates
{
    /// <summary>No message of the owner's has followed it yet.</summary>
    public const string Open = "open";

    /// <summary>The owner pressed one of its replies.</summary>
    public const string Chosen = "chosen";

    /// <summary>The owner answered with a message of their own.</summary>
    public const string Replied = "replied";

    /// <summary>
    /// A harness offer recorded without the goal it waits on (2026-12-11), which no answer can start: shown without its replies, with a
    /// sentence telling the owner to start the goal again.
    /// </summary>
    public const string Expired = "expired";
}

/// <summary>A file a turn changed, as its calls' receipts record it (plan revision 81, C26).</summary>
/// <param name="Path">The path relative to the workspace root, with <c>/</c> between its parts.</param>
/// <param name="Kind">One of <see cref="ChangeKinds"/>.</param>
/// <param name="Changes">How many calls of the turn changed it.</param>
/// <param name="Added">The lines its diffs add, summed; absent when one of its changes has no diff that was read.</param>
/// <param name="Removed">The lines its diffs remove, summed; absent as <paramref name="Added"/> is.</param>
public sealed record ConversationChangeBody(string Path, string Kind, int Changes, int? Added = null, int? Removed = null);

/// <summary>What a turn did to a file (C26), from the digests before its first change and after its last.</summary>
public static class ChangeKinds
{
    /// <summary>There was no file before.</summary>
    public const string Created = "created";

    /// <summary>The file changed.</summary>
    public const string Modified = "modified";

    /// <summary>There is no file after.</summary>
    public const string Deleted = "deleted";

    /// <summary>The file ended as it began.</summary>
    public const string Unchanged = "unchanged";

    /// <summary>A call that changed it failed after its effect began, so what the file holds is not known from the receipt.</summary>
    public const string Uncertain = "uncertain";
}

/// <summary>One answer of the model within a turn: what one recorded response said.</summary>
/// <param name="Request">The number of the request it answers, from 1.</param>
/// <param name="Text">The text for the user.</param>
/// <param name="TextTruncated">Whether <paramref name="Text"/> was cut.</param>
/// <param name="Thinking">The model's reasoning, as its provider gave it; empty when there was none.</param>
/// <param name="ThinkingTruncated">Whether <paramref name="Thinking"/> was cut.</param>
/// <param name="Tools">The names of the tools it called, in order. Their outcomes are not here (C13).</param>
/// <param name="Stop">Why the response ended.</param>
/// <param name="InputTokens">Input tokens the provider counted.</param>
/// <param name="OutputTokens">Output tokens the provider counted.</param>
/// <param name="ElapsedMs">From the journal time of the request's <c>turn.model_requested</c> to that of its <c>turn.model_responded</c>.</param>
/// <param name="Calls">Its tool calls with what became of each (plan revision 74, C17); absent from a Host before it.</param>
/// <param name="Timing">The server's own figures for the request (plan revision 75, C18); absent when its provider reported none.</param>
/// <param name="Images">
/// The pictures the answer shows (images out of 2026-12-05, row D-P8-110), as the Host kept them when it was final: each one its text
/// names as a Markdown image, by its key, and each the model returned itself. Absent when it shows none, and from a Host before it.
/// </param>
public sealed record ConversationAnswerBody(
    int Request,
    string Text,
    bool TextTruncated,
    string Thinking,
    bool ThinkingTruncated,
    IReadOnlyList<string> Tools,
    StopReason Stop,
    int InputTokens,
    int OutputTokens,
    long ElapsedMs,
    IReadOnlyList<ConversationCallBody>? Calls = null,
    ConversationTimingBody? Timing = null,
    IReadOnlyList<ConversationImageBody>? Images = null)
{
    /// <summary>The owner's update after this answer and all its calls, when one arrived before the next request.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Steering { get; init; }
}

/// <summary>
/// A picture shown in the transcript (images out of 2026-12-05, rows D-P8-110 and D-P8-111): kept in the blob store, read with
/// <c>image.read</c>; or, when it cannot be shown, the one sentence that says why.
/// </summary>
/// <param name="Target">Its key: <see cref="Model.AnswerPictures.Key"/> of the address an answer names it by, <c>model-image:</c> and a number, or <c>mcp-image:</c> and a number.</param>
/// <param name="Digest">Its blob; absent when it cannot be shown.</param>
/// <param name="Width">Its width in pixels; 0 for an SVG drawing.</param>
/// <param name="Height">Its height in pixels; 0 for an SVG drawing.</param>
/// <param name="MediaType"><c>image/png</c>, <c>image/jpeg</c> or <c>image/svg+xml</c>; absent when it cannot be shown.</param>
/// <param name="Problem">Why it is not shown, in one sentence; absent when it is.</param>
public sealed record ConversationImageBody(string Target, Sha256Digest? Digest = null, int Width = 0, int Height = 0, string? MediaType = null, string? Problem = null);

/// <summary>A server's own figures for one request (plan revision 75, C18), as its stored response keeps the latest.</summary>
/// <param name="PromptTokens">The prompt tokens the server processed, not counting those read from its cache.</param>
/// <param name="PromptMicros">The time it took to process them, in microseconds.</param>
/// <param name="Generated">The tokens it generated.</param>
/// <param name="GeneratedMicros">The time it took to generate them, in microseconds.</param>
public sealed record ConversationTimingBody(int PromptTokens, long PromptMicros, int Generated, long GeneratedMicros);

/// <summary>One tool call of an answer, and what became of it (plan revision 74, C17).</summary>
/// <param name="Id">The model's id for the call.</param>
/// <param name="Name">The tool the model named.</param>
/// <param name="Summary">The argument that says most about the call, such as a path or a command; empty when there is none.</param>
/// <param name="Arguments">The arguments as the model wrote them, cut at <see cref="ConversationLimits.MaxArgumentsLength"/>.</param>
/// <param name="Outcome">One of <see cref="CallOutcomes"/>.</param>
/// <param name="Detail">A failure's code, a denial's reason, or why the call was refused; absent otherwise.</param>
/// <param name="Sources">The web pages a web call drew on, with their sites' icons (plan revision 76, C21); absent for any other call.</param>
/// <param name="Level">One of <see cref="CallLevels"/> (plan revision 77, C22); absent while the call runs.</param>
/// <param name="Operation">The operation the call became (plan revision 89, C34); absent when it became none.</param>
/// <param name="Images">
/// The pictures its result holds, as an MCP tool's <c>image</c> content (images out of 2026-12-05, row D-P8-111), each kept in the blob
/// store; absent when it holds none, and from a Host before it.
/// </param>
/// <param name="ElapsedMs">
/// How long its operation ran, from its <c>op.started</c> to its end by the journal's times (2026-12-10); absent when it never started
/// (refused, denied before it ran) or has not ended, and from a Host before it.
/// </param>
/// <param name="FullRights">
/// True when the sandbox blocked the call and what is given here (its outcome, operation, detail and result) is the run offered again
/// with the user's full rights (2026-12-10), whatever became of that run; absent otherwise and from a Host before it.
/// </param>
/// <param name="ErrorCode">
/// The code its operation failed with, such as <c>AG1-TOL-005</c>, as its <c>op.failed</c> records it (2026-12-10); absent unless it
/// failed, and from a Host before it.
/// </param>
public sealed record ConversationCallBody(string Id, string Name, string Summary, string Arguments, string Outcome, string? Detail = null, IReadOnlyList<WebPageSource>? Sources = null, string? Level = null, OperationId? Operation = null, IReadOnlyList<ConversationImageBody>? Images = null, long? ElapsedMs = null, bool? FullRights = null, string? ErrorCode = null);

/// <summary>
/// What a call amounted to, for the reader (plan revision 77, C22): derived by the Host from the operation's end, its
/// receipt's error class and the catalog, never decided by it.
/// </summary>
public static class CallLevels
{
    /// <summary>It did what it was asked.</summary>
    public const string Complete = "complete";

    /// <summary>It found nothing, the user stopped it, or the turn ended before it ran.</summary>
    public const string Notice = "notice";

    /// <summary>It could not reach what it needed: a search that could not search, a site or network that failed.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>A limit or a rule stopped it: a time or output limit, a destination not allowed, a denial.</summary>
    public const string Attention = "attention";

    /// <summary>It failed, or its arguments were refused.</summary>
    public const string Failed = "failed";
}

/// <summary>What became of a tool call (C17).</summary>
public static class CallOutcomes
{
    /// <summary>It ran and succeeded.</summary>
    public const string Done = "done";

    /// <summary>It ran and failed.</summary>
    public const string Failed = "failed";

    /// <summary>It was not allowed: denied, its approval expired, or it was voided.</summary>
    public const string Denied = "denied";

    /// <summary>It was cancelled or interrupted.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The catalog refused its arguments, so it never became an operation.</summary>
    public const string Refused = "refused";

    /// <summary>Its operation has begun and not ended.</summary>
    public const string Running = "running";

    /// <summary>The turn ended before it ran.</summary>
    public const string NotRun = "notRun";
}

/// <summary>The bounds of <c>conversation.read</c> (C13).</summary>
public static class ConversationLimits
{
    /// <summary>The most turns one read returns.</summary>
    public const int MaxTurns = 20;

    /// <summary>A prompt, a text or a thinking longer than this many UTF-16 units is cut and flagged.</summary>
    public const int MaxTextLength = 262_144;

    /// <summary>A call's arguments longer than this many UTF-16 units are cut (C17).</summary>
    public const int MaxArgumentsLength = 4_096;

    /// <summary>A call's summary longer than this many UTF-16 units is cut (C17).</summary>
    public const int MaxSummaryLength = 160;

    /// <summary>A read stops adding turns before its turns' encoded size passes this, well under a frame's 16 MiB.</summary>
    public const int MaxBodyBytes = 8 * 1024 * 1024;

    /// <summary>The most files a turn's change card lists (C26).</summary>
    public const int MaxChanges = 200;

    /// <summary>A diff longer than this many bytes is not read to count its lines (C26).</summary>
    public const long MaxDiffBytes = 4L * 1024 * 1024;
}

/// <summary>
/// The run state of a session in <c>session.list</c> (C13), as the Host reads it from the journal. "Needs approval"
/// comes with the desktop's owner connection (slice 4).
/// </summary>
public static class SessionRunStates
{
    /// <summary>No turn is open, and no goal of the session waits for the user.</summary>
    public const string Idle = "idle";

    /// <summary>A turn of the session is open.</summary>
    public const string Running = "running";

    /// <summary>The session's goal stalled and waits to be resumed.</summary>
    public const string Stalled = "stalled";

    /// <summary>The owner paused the session's goal, which waits to be resumed (row D-P8-115).</summary>
    public const string Paused = "paused";

    /// <summary>The session's goal paused at a limit of its budget and waits for more, or to go on without limit (row D-P8-115).</summary>
    public const string PausedAtLimit = "pausedAtLimit";

    /// <summary>The session's goal waits for the owner's review.</summary>
    public const string ReviewRequired = "reviewRequired";

    /// <summary>A question of the session waits for an owner's answer (plan revision 83, C28).</summary>
    public const string NeedsApproval = "needsApproval";
}
