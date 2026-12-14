using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

// Context pass 2B: the context panel and the working-memory setting. context.read and context.mode.read are read-only and open to
// automation; context.mode.set is owner only. context.updated is sent once for every request a session compiles, and
// context.mode.changed whenever a setting changes.

/// <summary>The methods and events of the context panel and the working-memory setting (context pass 2B).</summary>
public static class ContextMethods
{
    /// <summary>What a session's last request held, by kind, and its working memory. Read-only; open to automation.</summary>
    public const string Read = "context.read";

    /// <summary>The working-memory setting of a model, of a session, or the default. Read-only; open to automation.</summary>
    public const string ModeRead = "context.mode.read";

    /// <summary>Owner only: sets the working memory of a model's sessions or of one session.</summary>
    public const string ModeSet = "context.mode.set";

    /// <summary>Event: a session compiled a request; what it holds. Not durable; the journal holds the same.</summary>
    public const string Updated = "context.updated";

    /// <summary>Event: a working-memory setting changed.</summary>
    public const string ModeChanged = "context.mode.changed";
}

/// <summary><c>context.read</c>: what a session's last request held.</summary>
/// <param name="SessionId">The session.</param>
public sealed record ContextReadBody(SessionId SessionId);

/// <summary>
/// What a session's last request held, for the context panel; also the body of the <c>context.updated</c> event. The seven kinds, with the
/// project's instructions when there are any, add up exactly to <paramref name="InView"/>, the figure the request was let through by. All
/// figures are tokens.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="Sent">Whether the session has compiled a request yet; when not, every figure is 0 and <paramref name="Reason"/> says so.</param>
/// <param name="Mode">The working memory: <c>auto</c>, <c>lean</c>, <c>balanced</c>, <c>roomy</c>, <c>fixed</c>, or <c>model</c> for a model's own default.</param>
/// <param name="Ceiling">The working memory's ceiling: what the view is kept under between rewrites.</param>
/// <param name="LowWater">What a rewrite brings the view down to.</param>
/// <param name="Reason">One plain sentence on why the working memory is what it is.</param>
/// <param name="SystemPrompt">The system prompt.</param>
/// <param name="Tools">The definitions of the harness's own tools.</param>
/// <param name="McpTools">The definitions of the tools that reach MCP servers.</param>
/// <param name="Memory">The memory and earlier episodes shown.</param>
/// <param name="WorkingState">The rest of the harness state: goal, focus, task notes, todo list, leases, files read.</param>
/// <param name="Messages">The conversation: prompts, answers, summaries and markers.</param>
/// <param name="ToolResults">Tool results, whole or in part.</param>
/// <param name="InView">The seven together.</param>
/// <param name="Window">The model's context window.</param>
/// <param name="Reserved">What is kept free for the answer.</param>
/// <param name="Free">What is left of the window: window, less what is in view and what is kept for the answer.</param>
/// <param name="Stored">Tokens of stored content the view shows only in part or not at all; the model can read all of it back.</param>
/// <param name="Retrievable">How many stored results, payloads and archives the model can read back by id.</param>
/// <param name="LastRewrite">One plain sentence on the last rewrite of the view and why; null when there has been none.</param>
/// <param name="Instructions">
/// The project's standing instructions the request was sent with (2026-12-10), counted in <paramref name="InView"/> beside the seven
/// kinds; absent when it had none.
/// </param>
/// <param name="InstructionsFile">The file they were read from, such as <c>AGENTS.md</c>; absent when the request had none.</param>
public sealed record ContextViewBody(
    SessionId SessionId,
    bool Sent,
    string Mode,
    long Ceiling,
    long LowWater,
    string Reason,
    long SystemPrompt,
    long Tools,
    long McpTools,
    long Memory,
    long WorkingState,
    long Messages,
    long ToolResults,
    long InView,
    long Window,
    long Reserved,
    long Free,
    long Stored,
    int Retrievable,
    string? LastRewrite = null,
    long? Instructions = null,
    string? InstructionsFile = null);

/// <summary><c>context.mode.read</c>: the working-memory setting of a model, or of a session; with neither, the default.</summary>
/// <param name="Profile">A model's profile id.</param>
/// <param name="SessionId">A session: its own setting, or the one it follows.</param>
public sealed record ContextModeReadBody(string? Profile = null, SessionId? SessionId = null);

/// <summary>
/// <c>context.mode.set</c>, owner only: the working memory of a model's sessions, or a session's own, which outranks its model's. It takes
/// effect at the session's next prompt and never discards what the provider has cached by itself.
/// </summary>
/// <param name="Mode"><c>auto</c>, <c>lean</c>, <c>balanced</c>, <c>roomy</c> or <c>fixed</c>; null with a session to let it follow its model again.</param>
/// <param name="Ceiling">For <c>fixed</c> only: the ceiling in tokens, 4,096 to 10,000,000.</param>
/// <param name="Profile">The model's profile id; null with a session.</param>
/// <param name="SessionId">The session; null for a model.</param>
public sealed record ContextModeSetBody(string? Mode = null, int? Ceiling = null, string? Profile = null, SessionId? SessionId = null);

/// <summary>A working-memory setting, as <c>context.mode.read</c> and <c>context.mode.set</c> answer it and <c>context.mode.changed</c> sends it.</summary>
/// <param name="Mode">The mode in force: <c>auto</c>, <c>lean</c>, <c>balanced</c>, <c>roomy</c> or <c>fixed</c>.</param>
/// <param name="Ceiling">For <c>fixed</c>: the ceiling in tokens.</param>
/// <param name="Profile">The model asked about or set; null for a session or the default.</param>
/// <param name="SessionId">The session asked about or set; null for a model or the default.</param>
/// <param name="From">Where the mode comes from: <c>session</c> (its own), <c>model</c> (its model's), or <c>default</c> (Auto).</param>
/// <param name="Reason">
/// In the answer of <c>context.mode.read</c> for a model (2026-12-03), one plain sentence for the Settings page: the sentence of the most
/// recent session of the model that has sent a request and follows the model's setting, such as "Kept at 64K: the model reads back
/// little."; for a model with no such session under Auto, where Auto starts and why, such as "Starts at 48K for a model on this PC and
/// adjusts as each session shows what it needs."; absent otherwise. Read-only.
/// </param>
public sealed record ContextModeBody(string Mode, string From, int? Ceiling = null, string? Profile = null, SessionId? SessionId = null, string? Reason = null);
