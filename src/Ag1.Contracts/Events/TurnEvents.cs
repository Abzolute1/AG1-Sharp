using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

/// <summary>
/// A completed owner image request. Only the prompt and the resulting clean PNG are referenced.
/// The source picture and mask remain outside the journal, and this event contributes no model context.
/// </summary>
public sealed record SessionImageCreated(TurnId TurnId, Sha256Digest Prompt, Sha256Digest Image, int Width, int Height, bool Edited) : EventPayload;

// Journal schema 3 (design spec P3.4 contracts 6, 7 and 11): a turn of a session and the model requests it
// makes. A turn is identified by its id; its session by the stream the events are appended to.

/// <summary>How a turn ended.</summary>
public enum TurnOutcome
{
    /// <summary>Never an outcome; the value of an unset field.</summary>
    None = 0,

    /// <summary>The model finished.</summary>
    EndTurn,

    /// <summary>The model's answer reached its token limit.</summary>
    MaxTokens,

    /// <summary>The model declined to answer.</summary>
    Refusal,

    /// <summary>The turn was cancelled.</summary>
    Cancelled,

    /// <summary>The turn made as many model requests as one turn may.</summary>
    RequestLimit,

    /// <summary>The turn could not go on: the provider failed, or an invariant did not hold.</summary>
    Failed,

    /// <summary>The Host stopped while the turn was open; recovery ended it.</summary>
    Interrupted,
}

/// <summary>A turn was admitted. What it may use is fixed from here: the tool surface and the policy.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Prompt">The digest of the user's message, which is stored as a blob.</param>
/// <param name="PromptBytes">The length of the user's message in bytes.</param>
/// <param name="ToolSurface">The digest of the canonical tool definitions offered to the model.</param>
/// <param name="PolicyRevision">The policy in force.</param>
/// <param name="GoalTurn">
/// Present only when the harness started the turn itself to carry the session's goal on (plan revision 171, row D-P8-93): which of the
/// goal's turns it is, the turn that started the goal being the first. Its prompt is then the harness's words, not the owner's. Absent
/// for a turn the owner's message started, and in events written before it.
/// </param>
public sealed record TurnStarted(
    TurnId TurnId,
    Sha256Digest Prompt,
    long PromptBytes,
    Sha256Digest ToolSurface,
    PolicyRevision PolicyRevision,
    int? GoalTurn = null) : EventPayload
{
    /// <summary>The prepared digest of one picture attached by the owner, established by the Host before this turn.</summary>
    public Sha256Digest? UploadedImage { get; init; }
}

/// <summary>What one compiled request consists of.</summary>
/// <param name="Messages">The number of messages in the history projection.</param>
/// <param name="HeadBytes">The size of the stable head: system prompt and tool definitions.</param>
/// <param name="HistoryBytes">The size of the history projection.</param>
/// <param name="TailBytes">The size of the request-local tail.</param>
/// <param name="EstimatedTokens">The estimated token count of the whole request.</param>
/// <param name="ExactTokens">
/// The count of a local server's own tokenizer, asked only when the estimate was within a set distance of the window (audit 2026-12-02,
/// V13): what decided whether the request fitted. Absent when none was asked, and in events written before it.
/// </param>
public sealed record ContextStats(int Messages, long HeadBytes, long HistoryBytes, long TailBytes, long EstimatedTokens, long? ExactTokens = null);

/// <summary>A request was compiled. Appended before the request is sent.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Request">The number of the request within the turn, starting at 1.</param>
/// <param name="RequestDigest">The digest of the request.</param>
/// <param name="Stats">What the request consists of.</param>
/// <param name="Compile">What the context compiler did for it (journal schema 4); absent on events written before it.</param>
/// <param name="Parts">The request's parts besides its conversation, by digest (journal schema 4); present exactly when <paramref name="Compile"/> is.</param>
public sealed record ContextCompiled(
    TurnId TurnId,
    int Request,
    Sha256Digest RequestDigest,
    ContextStats Stats,
    CompileReport? Compile = null,
    RequestParts? Parts = null) : EventPayload;

/// <summary>The request is about to leave for the model.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Request">The number of the request within the turn.</param>
/// <param name="RequestDigest">The digest of the request, which must be the one that was compiled.</param>
public sealed record TurnModelRequested(TurnId TurnId, int Request, Sha256Digest RequestDigest) : EventPayload;

/// <summary>The model answered. The raw response events are stored as a blob.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Request">The number of the request this answers.</param>
/// <param name="Response">The digest of the stored response events.</param>
/// <param name="ResponseBytes">The size of the stored response events.</param>
/// <param name="InputTokens">Input tokens the provider counted.</param>
/// <param name="OutputTokens">Output tokens the provider counted.</param>
/// <param name="Stop">Why the response ended.</param>
/// <param name="CachedInputTokens">
/// The part of <paramref name="InputTokens"/> the provider read from its cache (P5.4 contract 13, AC-5.14; plan revision
/// 65, design notes C5): 1 to <paramref name="InputTokens"/>, and absent when it reported
/// none. A new optional member under ADR-14, which the events written before it lack.
/// </param>
/// <param name="EstimatedTokens">
/// What this build estimated for the request this answers, the estimate its <c>context.compiled</c> recorded (audit 2026-12-02, V13): with
/// <paramref name="InputTokens"/> one (estimate, actual) pair, which the margin is sized from. Absent in events written before it.
/// </param>
/// <param name="RequestBody">
/// The digest of the body the provider's adapter actually sent for the request, as it reported it with the response's first event (audit
/// 2026-12-02, V15). Absent when the adapter reported none, as a scripted model does, and in events written before it.
/// </param>
/// <param name="PrefillTokens">
/// How many tokens of the request the model's server evaluated before it began to answer, as a local server reports it (context pass 2B):
/// the part its prompt cache did not hold. With <paramref name="PrefillMicros"/> it measures what a rewrite of the context costs on this
/// model in time. Absent when the server reported none, and in events written before it.
/// </param>
/// <param name="PrefillMicros">The time the server took to evaluate those tokens, in microseconds; absent with <paramref name="PrefillTokens"/>.</param>
public sealed record TurnModelResponded(
    TurnId TurnId,
    int Request,
    Sha256Digest Response,
    long ResponseBytes,
    int InputTokens,
    int OutputTokens,
    StopReason Stop,
    int? CachedInputTokens = null,
    long? EstimatedTokens = null,
    Sha256Digest? RequestBody = null,
    int? PrefillTokens = null,
    long? PrefillMicros = null) : EventPayload;

/// <summary>
/// A failed attempt of a request is sent again (P5.4 contract 9; plan revision 64, design notes
/// C3, C5). The same compiled request leaves again after the wait.
/// </summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Request">The number of the request within the turn, which was compiled and sent.</param>
/// <param name="Attempt">The number of the attempt about to be made: 2 to 4.</param>
/// <param name="DelayMs">The wait before it, in milliseconds.</param>
/// <param name="Class">The class of the failure that is retried.</param>
/// <param name="Code">The failure's code.</param>
public sealed record TurnRetryScheduled(TurnId TurnId, int Request, int Attempt, int DelayMs, ErrorClass Class, string Code) : EventPayload;

/// <summary>
/// The answer a failed attempt had begun is discarded and never reaches the context (P5.4 contract 9; plan revision 64,
/// C3, C5). Its stored response events are named, so what was received is kept.
/// </summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Request">The number of the request within the turn.</param>
/// <param name="Attempt">The number of the attempt that failed: 1 to 3.</param>
/// <param name="Response">The digest of the attempt's stored response events.</param>
/// <param name="ResponseBytes">Their size.</param>
public sealed record TurnResponseDiscarded(TurnId TurnId, int Request, int Attempt, Sha256Digest Response, long ResponseBytes) : EventPayload;

/// <summary>The turn is over.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="SourceRevision">
/// The stall triple at the turn's end, its first part: the <c>stat</c> source revision (P4.4 contract 12; journal
/// schema 6, the three parts are optional members of ADR-14). All three are given for a turn of a session with an
/// active goal, unless recovery ended the turn as interrupted; none otherwise.
/// </param>
/// <param name="VerificationStatus">The triple's second part: the digest of each pinned verifier's id and latest status.</param>
/// <param name="Progress">The triple's third part: the digest of the task-state entries and todo items with their statuses, and the receipt ids.</param>
public sealed record TurnEnded(
    TurnId TurnId,
    TurnOutcome Outcome,
    Sha256Digest? SourceRevision = null,
    Sha256Digest? VerificationStatus = null,
    Sha256Digest? Progress = null) : EventPayload;

/// <summary>The session took in content from outside the workspace and stays tainted (SI-07).</summary>
/// <param name="Source">The source class of the content, for example <c>file:outside-workspace</c>.</param>
/// <param name="OperationId">The operation that brought it in, when there is one.</param>
public sealed record SessionTainted(string Source, OperationId? OperationId = null) : EventPayload;
