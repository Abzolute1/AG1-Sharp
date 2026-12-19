using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 4 (design spec §7.12, P4.4 contracts 19 and 20): the durable side of context virtualization.
// Everything a model is sent is stored when it is first produced and named here by its digest: each message as
// it was written, each form that later stands in its place, the markers, the tail and the head (CV-8). A ledger
// entry says how far one message has been reduced. A message is named by its position in the session's
// conversation, counted from 1; the position of a message never changes.

/// <summary>
/// How far a message has been reduced in the projection (§7.12.3). The rungs are ordered, and a message's rung
/// only ever increases (CV-6): each rung includes what the rungs below it did to the message.
/// </summary>
public enum Rung
{
    /// <summary>The message is sent as it was written. Never recorded: the absence of an entry says it.</summary>
    Verbatim = 0,

    /// <summary>R1: a tool result is replaced by a stub that names the artifact holding it.</summary>
    ResultStub = 1,

    /// <summary>R2: the large arguments of a completed <c>write</c> or <c>edit</c> call are replaced by a reference.</summary>
    PayloadStub = 2,

    /// <summary>R3: the reasoning of an assistant message is removed.</summary>
    ThinkingDropped = 3,

    /// <summary>R4: a stub is replaced by a one-line marker.</summary>
    MetadataEvicted = 4,

    /// <summary>R5: a tool round, its call and its result, is removed.</summary>
    RoundPruned = 5,

    /// <summary>R6: a whole closed segment is removed behind one custody marker.</summary>
    SegmentArchived = 6,

    /// <summary>R7: the message is covered by an activated summary.</summary>
    Summarised = 7,
}

/// <summary>What an artifact's content is.</summary>
public enum ArtifactKind
{
    /// <summary>Never a kind; the value of an unset field.</summary>
    None = 0,

    /// <summary>The text of a tool result exactly as it was placed in the model's context, before its envelope.</summary>
    Result,

    /// <summary>The arguments of one tool call exactly as they were placed in the model's context.</summary>
    Payload,

    /// <summary>One named output stream of an operation.</summary>
    Output,
}

/// <summary>Why a request changed bytes that an earlier request had already sent (§7.12.6 rule 1).</summary>
public enum RebaseReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>The fixed cost and the history exceeded the working target.</summary>
    Pressure,

    /// <summary>The configuration key changed; the ledger starts again from a canonical compile.</summary>
    ConfigurationChanged,

    /// <summary>A summary was activated.</summary>
    CompactionActivated,

    /// <summary>The session came back after recovery under another configuration key; the ledger starts again.</summary>
    Resumed,
}

/// <summary>The two markers a projection can hold (§7.12.3).</summary>
public enum MarkerKind
{
    /// <summary>Never a kind; the value of an unset field.</summary>
    None = 0,

    /// <summary>Stands where the first pruned tool round stood.</summary>
    Catalog,

    /// <summary>Stands where the first archived message stood.</summary>
    Custody,

    /// <summary>The summary of an activated compaction, where the first summarised message stood (plan revision 48, C2).</summary>
    Summary,
}

/// <summary>
/// <c>artifact.recorded</c>: content that entered, or is about to enter, the model's context can now be
/// referred to by an identifier. The content is the stored blob <paramref name="Sha256"/> and nothing else:
/// reading an artifact returns those bytes, whatever build reads them (§7.12.5, CV-8).
/// </summary>
/// <param name="ArtifactId">The artifact.</param>
/// <param name="Kind">What the content is.</param>
/// <param name="Sha256">The digest of the content, under which it is stored.</param>
/// <param name="Bytes">The size of the content in bytes.</param>
/// <param name="Tool">The tool the content belongs to.</param>
/// <param name="OperationId">The operation whose result or output this is; absent for a payload.</param>
/// <param name="TurnId">The turn of the answer a payload is part of; absent otherwise.</param>
/// <param name="Selector">The tool call id of a payload, or the name of an output stream; absent for a result.</param>
/// <param name="MessageSeq">The message of the conversation the content belongs to; absent for an output.</param>
/// <param name="FileReference">For a result that shows lines of a file: the file, as <c>file:&lt;path&gt;@sha256:&lt;hex&gt;</c>.</param>
/// <param name="Lines">For such a result: the lines shown, as <c>first-last</c>.</param>
public sealed record ArtifactRecorded(
    ArtifactId ArtifactId,
    ArtifactKind Kind,
    Sha256Digest Sha256,
    long Bytes,
    string Tool,
    OperationId? OperationId = null,
    TurnId? TurnId = null,
    string? Selector = null,
    long? MessageSeq = null,
    string? FileReference = null,
    string? Lines = null) : EventPayload;

/// <summary>One message of a conversation as it was first written, by the digest it is stored under.</summary>
/// <param name="MessageSeq">The message's position in the session's conversation, counted from 1.</param>
/// <param name="Digest">The digest of the message's canonical JSON, which is stored as a blob.</param>
/// <param name="Bytes">The size of that JSON.</param>
public sealed record RecordedMessage(long MessageSeq, Sha256Digest Digest, long Bytes);

/// <summary>
/// <c>context.recorded</c>: messages joined the session's conversation, each worded once and stored. A message
/// is recorded at the moment it is produced: the user's message in the batch that starts its turn, an answer in
/// the batch that records the model's response, a tool result as soon as it is resolved. So every message is
/// in the journal before any request can show it, and nothing that is stored is ever worded again (CV-8). The
/// positions continue the conversation without a gap.
/// </summary>
/// <param name="TurnId">The open turn in which the messages were recorded.</param>
/// <param name="Messages">The messages, in the order of their positions.</param>
public sealed record ContextRecorded(TurnId TurnId, IReadOnlyList<RecordedMessage> Messages) : EventPayload
{
    /// <summary>The request whose answer and complete tool batch precede this single owner message, if it arrived mid-turn.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SteeredAfter { get; init; }

    /// <summary>Maximum length of one mid-turn text update, in UTF-16 code units.</summary>
    public const int MaxSteeringChars = 8_192;

    /// <summary>The most messages one event carries; more go into several events of the same batch.</summary>
    public const int MaxEntries = 2_000;

    /// <summary>Value equality, including the messages one by one.</summary>
    public bool Equals(ContextRecorded? other) =>
        other is not null && TurnId == other.TurnId && SteeredAfter == other.SteeredAfter && Messages.SequenceEqual(other.Messages);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(TurnId, Messages.Count, SteeredAfter);
}

/// <summary>
/// <c>context.migrated</c>: the boundary of replay in a session that made requests before its conversation was
/// recorded (journal schema 3). It is appended once, in the batch that first records the conversation. The
/// requests before it were sent from text that was rendered and not stored; they cannot be put together again
/// byte for byte. Every request after it can.
/// </summary>
/// <param name="TurnId">The open turn in which the conversation was first recorded.</param>
/// <param name="Requests">How many model requests the session had made before.</param>
public sealed record ContextMigrated(TurnId TurnId, int Requests) : EventPayload;

/// <summary>
/// <c>context.calibrated</c>: the token-estimate calibration factor a session compiles under changes (P5.4 contract 10;
/// plan revision 65, design notes C1, C4). It is appended in the batch of the first compile
/// that uses it, before that compile's rebase, so the journal names the factor every request was compiled under. The
/// factor is held in ten-thousandths, an integer the journal's canonical JSON keeps exactly.
/// </summary>
/// <param name="TurnId">The open turn.</param>
/// <param name="Request">The request that is compiled under it.</param>
/// <param name="FactorTenThousandths">The factor times 10,000: <see cref="MinFactor"/> to <see cref="MaxFactor"/>.</param>
public sealed record ContextCalibrated(TurnId TurnId, int Request, int FactorTenThousandths) : EventPayload
{
    /// <summary>
    /// The factor's bounds in ten-thousandths: [0.5, 9.0]. Contract 10's clamp was [0.5, 2.0], under which dense text — CJK, base64,
    /// minified JSON — was always counted short (audit 2026-12-02, V13): a tokenizer that falls back to bytes writes up to three tokens
    /// for a UTF-16 unit, nine times a third of a unit.
    /// </summary>
    public const int MinFactor = 5_000, MaxFactor = 90_000;
}

/// <summary>
/// <c>context.calibration_seeded</c>: a session's calibration is seeded from the exact count of its first request's
/// history text, the user's first message, by a local server's own tokenizer (P5.4 contract 10, AS-21; plan revision 65,
/// design notes C4). It is appended once, before the session's first compile, which is
/// compiled under the ratio of the two counts, clamped and rounded.
/// </summary>
/// <param name="TurnId">The open turn, about to compile its first request.</param>
/// <param name="ExactTokens">The server's count of the text.</param>
/// <param name="EstimatedTokens">The heuristic estimate of the same text, ⌈UTF-16 units / 3⌉.</param>
public sealed record ContextCalibrationSeeded(TurnId TurnId, int ExactTokens, int EstimatedTokens) : EventPayload;
/// <summary>One entry of the reduction ledger.</summary>
/// <param name="MessageSeq">The message, by its position in the session's conversation, counted from 1.</param>
/// <param name="Rung">The rung the message is at from now on.</param>
/// <param name="StubDigest">The digest of the stored message that stands in the message's place; absent when nothing does.</param>
/// <param name="ArtifactId">The artifact that holds what was taken out, when one does.</param>
public sealed record ReducedMessage(long MessageSeq, Rung Rung, Sha256Digest? StubDigest = null, ArtifactId? ArtifactId = null);

/// <summary>
/// <c>context.reduced</c>: messages moved up the reduction ladder. Appended in the batch of the request that
/// first shows them reduced, before that request is sent. An entry is never rewritten.
/// </summary>
/// <param name="TurnId">The turn of the request.</param>
/// <param name="Request">The number of the request within the turn.</param>
/// <param name="Entries">The messages that moved, in the order of their positions.</param>
public sealed record ContextReduced(TurnId TurnId, int Request, IReadOnlyList<ReducedMessage> Entries) : EventPayload
{
    /// <summary>The most entries one event carries; a compile that moves more appends several events.</summary>
    public const int MaxEntries = 2_000;

    /// <summary>Value equality, including the entries one by one.</summary>
    public bool Equals(ContextReduced? other) =>
        other is not null && TurnId == other.TurnId && Request == other.Request && Entries.SequenceEqual(other.Entries);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(TurnId, Request, Entries.Count);
}

/// <summary>
/// <c>context.rebased</c>: the request that follows in the same batch changes bytes an earlier request sent.
/// </summary>
/// <param name="TurnId">The turn of the request.</param>
/// <param name="Request">The number of the request within the turn.</param>
/// <param name="Reason">Why.</param>
/// <param name="FirstChangedIndex">How many messages of the earlier projection stand unchanged before the first change.</param>
/// <param name="TokensBefore">The estimated tokens of the history before the rebase.</param>
/// <param name="TokensAfter">The estimated tokens of the history after it.</param>
/// <param name="Key">
/// The configuration key from now on. Present exactly when the reason is a changed key, and then the ledger
/// starts again: every message counts as verbatim until an entry after this event says otherwise.
/// </param>
/// <param name="Rewrite">
/// The rewrite scheduler's decision that made this rebase (context pass 2B): what it was for, what it cost the provider's prompt cache and
/// what it saved. Absent for a rebase no scheduler decided, and in events written before it.
/// </param>
public sealed record ContextRebased(
    TurnId TurnId,
    int Request,
    RebaseReason Reason,
    int FirstChangedIndex,
    long TokensBefore,
    long TokensAfter,
    Sha256Digest? Key = null,
    RewriteReport? Rewrite = null) : EventPayload;

/// <summary>How many messages of a conversation stand at each rung above verbatim.</summary>
public sealed record RungCounts(
    int ResultStub,
    int PayloadStub,
    int ThinkingDropped,
    int MetadataEvicted,
    int RoundPruned,
    int SegmentArchived,
    int Summarised);

/// <summary>A marker of a request, by the digest it is stored under.</summary>
/// <param name="Kind">Which marker.</param>
/// <param name="BeforeSeq">The message it stands before.</param>
/// <param name="Digest">The digest of the marker's canonical JSON, which is stored as a blob.</param>
/// <param name="State">What the marker was written for; a marker is written again only when this changes.</param>
public sealed record MarkerRecord(MarkerKind Kind, long BeforeSeq, Sha256Digest Digest, string State)
{
    /// <summary>The stored skills message immediately after this marker, if the compiler reattached one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Sha256Digest? KeptSkills { get; init; }
}

/// <summary>
/// The project's standing instructions a request was sent with (project instructions of 2026-12-10): the file they were read from in the
/// workspace's root, and the framed text the model was shown, by the digest it is stored under. A request of a session whose file changed
/// names another digest from the next turn on, so the journal records each change and a replay shows the text as it was sent.
/// </summary>
/// <param name="File">The file's name as the workspace holds it, such as <c>AGENTS.md</c>.</param>
/// <param name="Digest">The digest of the framed text as UTF-8, which is stored as a blob.</param>
/// <param name="Bytes">The file's size when it was read, in bytes.</param>
/// <param name="Cut">Whether the file was larger than the model is given, so that only its start was sent.</param>
public sealed record InstructionsRecord(string File, Sha256Digest Digest, long Bytes, bool Cut);

/// <summary>
/// Everything of a request besides its conversation, by digest. With the recorded messages and the ledger it
/// names every byte of the request, so the request can be put together again from stored bytes alone.
/// </summary>
/// <param name="System">The stored system prompt.</param>
/// <param name="Tools">The stored tool definitions.</param>
/// <param name="Tail">The stored request-local tail.</param>
/// <param name="MaxOutputTokens">The most tokens the answer may have.</param>
/// <param name="Effort">The reasoning effort asked for.</param>
/// <param name="Markers">The markers in the history, in the order they stand.</param>
/// <param name="Instructions">
/// The project's standing instructions the request was sent with, after the system prompt (2026-12-10); absent when it had none, and in
/// events written before them.
/// </param>
public sealed record RequestParts(
    Sha256Digest System,
    Sha256Digest Tools,
    Sha256Digest Tail,
    int MaxOutputTokens,
    ModelEffort Effort,
    IReadOnlyList<MarkerRecord> Markers,
    InstructionsRecord? Instructions = null)
{
    /// <summary>Value equality, including the markers one by one.</summary>
    public bool Equals(RequestParts? other) =>
        other is not null
        && System == other.System
        && Tools == other.Tools
        && Tail == other.Tail
        && MaxOutputTokens == other.MaxOutputTokens
        && Effort == other.Effort
        && Markers.SequenceEqual(other.Markers)
        && Instructions == other.Instructions;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(System, Tools, Tail, MaxOutputTokens, Effort, Markers.Count, Instructions);
}

/// <summary>The statistics of one compile (§7.12.7). Token counts are estimates.</summary>
/// <param name="Key">The configuration key the request was compiled under.</param>
/// <param name="TokensBefore">The history as the ledger had it before this compile.</param>
/// <param name="TokensAfter">The history as it is sent.</param>
/// <param name="Target">The working target <c>T</c>.</param>
/// <param name="LowWater">The low-water mark <c>L</c>.</param>
/// <param name="FixedTokens">The fixed cost <c>F</c>: the stable head and the request-local tail.</param>
/// <param name="ProtectedMessages">How many messages the protected window and the leases hold.</param>
/// <param name="LeasedTokens">The tokens kept in view by leases beyond the protected window.</param>
/// <param name="ResidentStubTokens">The tokens of the stubs in view.</param>
/// <param name="Headroom">What is left below the target.</param>
/// <param name="OverTargetTokens">By how much the request exceeds the target; above zero only when protected content alone does.</param>
/// <param name="UnchangedPrefix">How many messages an earlier request sent stand unchanged at the start.</param>
/// <param name="Rebase">Whether the request changes bytes an earlier request sent.</param>
/// <param name="AtRung">How many messages stand at each rung.</param>
/// <param name="Correction">
/// What the estimate of the request was corrected by (audit 2026-12-02, V13): what the provider counted for the last answered request
/// less this build's estimate of it, while the projection only grew since. Absent when there was none, and in reports written before it.
/// </param>
/// <param name="Working">The working memory the request was compiled under (context pass 2B); absent in reports written before it.</param>
/// <param name="View">What the request holds, by kind, and what is kept outside it (context pass 2B); absent in reports written before it.</param>
/// <param name="FetchedBack">
/// How many times, since the prompt, the model read back with <c>artifact</c> stored content that the request shows only as a stub or less,
/// other than a result that was shown in part when it arrived (context pass 2B): what tells Auto the view is too lean. Absent when none.
/// </param>
public sealed record CompileReport(
    Sha256Digest Key,
    long TokensBefore,
    long TokensAfter,
    long Target,
    long LowWater,
    long FixedTokens,
    int ProtectedMessages,
    long LeasedTokens,
    long ResidentStubTokens,
    long Headroom,
    long OverTargetTokens,
    int UnchangedPrefix,
    bool Rebase,
    RungCounts AtRung,
    long? Correction = null,
    WorkingReport? Working = null,
    ViewReport? View = null,
    int? FetchedBack = null);

/// <summary>
/// How much of a model's window a session works in (context pass 2B). The working memory is the ceiling the view is kept under between
/// rewrites and the low-water mark a rewrite brings it down to; neither is part of the configuration key, so a change never discards the
/// provider's prompt cache by itself.
/// </summary>
public enum WorkingMode
{
    /// <summary>Never a mode; the value of an unset field.</summary>
    None = 0,

    /// <summary>The harness sets the ceiling from what it measures of the model and the session.</summary>
    Auto,

    /// <summary>A small share of the usable window: fastest, and the model reads stored content back more often.</summary>
    Lean,

    /// <summary>About half of the usable window.</summary>
    Balanced,

    /// <summary>Most of the usable window: fewest reads back, slowest and most costly requests.</summary>
    Roomy,

    /// <summary>A ceiling the owner gave in tokens.</summary>
    Fixed,
}

/// <summary>Why the working memory is what it is: the rule that decided it last (context pass 2B).</summary>
public enum WorkingReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>A fixed mode or a ceiling the owner gave.</summary>
    Setting,

    /// <summary>Auto, before the session has shown enough: the model's starting value.</summary>
    Prior,

    /// <summary>Auto raised it: the model read back stored content often.</summary>
    FetchBacks,

    /// <summary>Auto lowered it: the model read nothing back for a long stretch although content was stored.</summary>
    Quiet,

    /// <summary>Auto lowered it: reading a whole view takes this model too long.</summary>
    SlowPrefill,

    /// <summary>The room the window leaves after the answer and the margin bounds it.</summary>
    Room,

    /// <summary>Auto kept it: no signal was strong enough to move it, or it moved too recently.</summary>
    Hold,
}

/// <summary>What a rewrite of the sent context was for (context pass 2B).</summary>
public enum RewriteTrigger
{
    /// <summary>Never a trigger; the value of an unset field.</summary>
    None = 0,

    /// <summary>A new prompt found the view above its ceiling.</summary>
    PromptBoundary,

    /// <summary>The provider's prompt cache had expired since the last request, so rewriting cost nothing.</summary>
    ColdCache,

    /// <summary>Within a turn, the next request would not have fitted.</summary>
    Headroom,
}

/// <summary>The working memory one request was compiled under (context pass 2B).</summary>
/// <param name="Mode">The mode in force.</param>
/// <param name="Ceiling">The ceiling, in estimated tokens: the working target <c>T</c>.</param>
/// <param name="LowWater">What a rewrite brings the view down to: the low-water mark <c>L</c>.</param>
/// <param name="Reason">The rule that set them.</param>
/// <param name="Inputs">What Auto decided from; present when Auto decided at this request, absent when the decision stood.</param>
public sealed record WorkingReport(WorkingMode Mode, long Ceiling, long LowWater, WorkingReason Reason, WorkingInputs? Inputs = null);

/// <summary>Everything Auto's decision is a function of, so that it can be decided again from the journal alone (context pass 2B).</summary>
/// <param name="Window">The model's context window.</param>
/// <param name="Output">The tokens kept for the answer.</param>
/// <param name="Margin">The tokens kept for what an estimate may err by.</param>
/// <param name="Head">The estimated tokens of the system prompt and the tool definitions.</param>
/// <param name="Prior">The model's starting ceiling.</param>
/// <param name="PreviousCeiling">The ceiling before this decision; 0 for the first.</param>
/// <param name="Turns">How many prompts the session has had.</param>
/// <param name="TurnsSinceChange">How many prompts since the ceiling last moved.</param>
/// <param name="FetchBacks">How many times the model read back stored content over the last <paramref name="FetchTurns"/> prompts.</param>
/// <param name="FetchTurns">How many prompts <paramref name="FetchBacks"/> covers.</param>
/// <param name="GrowthPerTurn">How much the view grew per prompt, on average, over the recent prompts.</param>
/// <param name="PrefillPerSecond">How many tokens a second the model's server reads a prompt at, 0 before one was measured.</param>
/// <param name="CacheSeen">Whether the provider reported reading from its prompt cache.</param>
/// <param name="RewritesFree">Whether a rewrite costs nothing here: the provider keeps no prompt cache that the session has seen work.</param>
/// <param name="Rewrites">How many rewrites the session has had.</param>
/// <param name="LastReached">Whether the last rewrite brought the view down to its low-water mark; true before any.</param>
public sealed record WorkingInputs(
    long Window,
    long Output,
    long Margin,
    long Head,
    long Prior,
    long PreviousCeiling,
    int Turns,
    int TurnsSinceChange,
    int FetchBacks,
    int FetchTurns,
    long GrowthPerTurn,
    long PrefillPerSecond,
    bool CacheSeen,
    bool RewritesFree,
    int Rewrites,
    bool LastReached = true);

/// <summary>One rewrite of the sent context, as the scheduler decided it (context pass 2B).</summary>
/// <param name="Trigger">What it was for.</param>
/// <param name="CacheLostTokens">The estimated tokens after the first change, which the provider reads again without its cache.</param>
/// <param name="SavedTokens">How many estimated tokens the view lost.</param>
/// <param name="ReachedLowWater">Whether the view came down to the low-water mark; when not, what is protected kept it above.</param>
/// <param name="IdleSeconds">For a cold cache: how long the session had sent nothing.</param>
public sealed record RewriteReport(RewriteTrigger Trigger, long CacheLostTokens, long SavedTokens, bool ReachedLowWater, long? IdleSeconds = null);

/// <summary>
/// What one request holds, by kind, in estimated tokens (context pass 2B). The seven kinds, and the project's instructions when the
/// request has them, add up exactly to <paramref name="Total"/>, the figure the request gate decided by: the server's exact count when one
/// was taken, the estimate otherwise.
/// </summary>
/// <param name="SystemPrompt">The system prompt.</param>
/// <param name="Tools">The definitions of the harness's own tools.</param>
/// <param name="McpTools">The definitions of the tools that reach MCP servers.</param>
/// <param name="Memory">The memory and the earlier episodes the harness shows.</param>
/// <param name="WorkingState">The rest of the harness state: mode, goal, focus, task state, todo list, leases, files read.</param>
/// <param name="Messages">The conversation: prompts, answers, earlier states, summaries and markers.</param>
/// <param name="ToolResults">Tool results, whole or as stubs.</param>
/// <param name="Total">The figure the request gate decided by.</param>
/// <param name="Window">The model's context window.</param>
/// <param name="Reserved">The tokens kept for the answer.</param>
/// <param name="OutsideView">The estimated tokens of stored content the view does not show as written.</param>
/// <param name="Retrievable">How many stored results, payloads and archives the model can read back by id.</param>
/// <param name="Instructions">
/// The project's standing instructions (2026-12-10), with their framing; absent when the request had none, and in reports written before them.
/// </param>
public sealed record ViewReport(
    long SystemPrompt,
    long Tools,
    long McpTools,
    long Memory,
    long WorkingState,
    long Messages,
    long ToolResults,
    long Total,
    long Window,
    long Reserved,
    long OutsideView,
    int Retrievable,
    long? Instructions = null);
