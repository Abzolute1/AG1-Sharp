namespace Ag1.Contracts.Ipc;

/// <summary>
/// The methods between a UI client and the Host (design spec §7.5, the P3 subset) and the events the Host
/// sends. <c>session.list</c>, <c>workspace.list</c>, <c>host.status</c> and <c>host.stop</c> serve the CLI
/// commands of P3.4 contract 10. Methods of later phases are named so that they can be answered as unavailable
/// rather than as unknown.
/// </summary>
public static class UiMethods
{
    /// <summary>Creates a session for a granted workspace.</summary>
    public const string SessionCreate = "session.create";

    /// <summary>Loads a session and, if it is suspended, resumes it.</summary>
    public const string SessionResume = "session.resume";

    /// <summary>Closes a session.</summary>
    public const string SessionClose = "session.close";

    /// <summary>Lists every session.</summary>
    public const string SessionList = "session.list";

    /// <summary>
    /// Runs one turn; the response arrives when the turn has ended. Cancelling the request cancels the turn. The turn belongs to the
    /// session, not to the connection (audit 2026-12-02, P7): when the client goes away it runs on, and a client that comes back
    /// follows it through <c>events.subscribe</c>, <c>conversation.read</c> and <c>session.list</c>, and stops it with <see cref="TurnStop"/>.
    /// </summary>
    public const string PromptSend = "prompt.send";

    /// <summary>Stops the turn a session runs now (P7); answered with <c>TurnStopResultBody</c>. Open to <c>automation</c>, as <c>prompt.send</c> is.</summary>
    public const string TurnStop = "turn.stop";

    /// <summary>Asks to add the owner's text to this specific turn once its current model and tool work has settled.</summary>
    public const string TurnSteer = "turn.steer";

    /// <summary>Answers an approval. Owner only.</summary>
    public const string ApprovalAnswer = "approval.answer";

    /// <summary>Reads journal events by sequence number.</summary>
    public const string JournalRead = "journal.read";

    /// <summary>Reads a session's turns with their words (plan revision 73, row D-P6-03). Read-only.</summary>
    public const string ConversationRead = "conversation.read";

    /// <summary>A page of one tool call's result, as the tool recorded it (2026-12-03). Read-only; open to automation.</summary>
    public const string ConversationResult = "conversation.result";

    /// <summary>A session's goal, todo list, task notes and focus (plan revision 78, C23). Read-only; open to automation.</summary>
    public const string TaskRead = "task.read";

    /// <summary>One plan of a session's goal, with its text (plan revision 81, C26). Read-only; open to automation.</summary>
    public const string PlanRead = "plan.read";

    /// <summary>What waits for the owner's review of a session's goal (plan revision 84, C29). Read-only; open to automation.</summary>
    public const string ReviewRead = "review.read";

    /// <summary>
    /// A session's latest goal, active or ended: its phase, its budgets and what it spent, and its checks (plan revision 165, row
    /// D-P8-87). Read-only; open to automation.
    /// </summary>
    public const string GoalRead = "goal.read";

    /// <summary>Starts the stream of events on this connection.</summary>
    public const string EventsSubscribe = "events.subscribe";

    /// <summary>Grants a directory as a workspace. Owner only.</summary>
    public const string WorkspaceGrant = "workspace.grant";

    /// <summary>Revokes a workspace. Owner only.</summary>
    public const string WorkspaceRevoke = "workspace.revoke";

    /// <summary>Lists the granted workspaces.</summary>
    public const string WorkspaceList = "workspace.list";

    /// <summary>The active toolchain grants (audit 2026-12-02, C4). Read-only; open to <c>automation</c>.</summary>
    public const string ToolchainList = "toolchain.list";

    /// <summary>The standard toolchain installs and package caches the Host finds on this machine (audit 2026-12-02, C4). Read-only; open to <c>automation</c>.</summary>
    public const string ToolchainDetect = "toolchain.detect";

    /// <summary>Owner only: grants a toolchain directory or a package cache to every container, asked of the owner who sends it (audit 2026-12-02, C4).</summary>
    public const string ToolchainGrant = "toolchain.grant";

    /// <summary>Owner only: revokes a toolchain grant, asked of the owner who sends it (audit 2026-12-02, C4).</summary>
    public const string ToolchainRevoke = "toolchain.revoke";

    /// <summary>Lists the provider profiles and the one in use (plan revision 86, C31), for a session when it names one (audit 2026-12-02, P1).</summary>
    public const string ModelList = "model.list";

    /// <summary>Owner only: chooses the model of a session, or the default for new sessions, and its effort (audit 2026-12-02, P1).</summary>
    public const string ModelSet = "model.set";

    /// <summary>Owner only: adds a provider profile to the owner's store, or replaces one of the same id (P1).</summary>
    public const string ModelAdd = "model.add";

    /// <summary>Owner only: removes a provider profile from the owner's store (P1).</summary>
    public const string ModelRemove = "model.remove";

    /// <summary>Owner only: whether a model is offered in the model picker (provider setup of 2026-12-03).</summary>
    public const string ModelShow = "model.show";

    /// <summary>What the model requests used and cost, per session, day and model, with the totals (the cost meter of 2026-12-03).</summary>
    public const string UsageRead = "usage.read";

    /// <summary>The owner's spend limits and what they count today (the cost meter of 2026-12-03).</summary>
    public const string UsageLimitRead = "usage.limit.read";

    /// <summary>Owner only: sets the spend limits, per session and per day; none by default (the cost meter of 2026-12-03).</summary>
    public const string UsageLimitSet = "usage.limit.set";

    /// <summary>Owner only: every provider of the catalog and every model server found on this PC, connected or not, with their models (provider setup of 2026-12-03).</summary>
    public const string ProviderList = "provider.list";

    /// <summary>Owner only: checks a provider's key and stores it in the vault; the key is never sent back (provider setup of 2026-12-03).</summary>
    public const string ProviderSetKey = "provider.key.set";

    /// <summary>Owner only: removes a provider's key from the vault (provider setup of 2026-12-03).</summary>
    public const string ProviderRemoveKey = "provider.key.remove";

    /// <summary>Owner only: checks a provider's stored key, or a server, again and reads its list of models (provider setup of 2026-12-03).</summary>
    public const string ProviderCheck = "provider.check";

    /// <summary>Lists a session's workers and background tasks (plan revision 89, C34).</summary>
    public const string WorkRead = "work.read";

    /// <summary>Stops one of a session's workers at once (plan revision 89, C34).</summary>
    public const string WorkStop = "work.stop";

    /// <summary>Reads the policy.</summary>
    public const string PolicyGet = "policy.get";

    /// <summary>Changes the policy. Owner only.</summary>
    public const string PolicySet = "policy.set";

    /// <summary>Describes the Host and the role this connection was given.</summary>
    public const string HostStatus = "host.status";

    /// <summary>The folder the Host writes its log in (audit 2026-12-02, P4), for a client to open. Open to <c>automation</c>.</summary>
    public const string HostLogs = "host.logs";

    /// <summary>Stops the Host. Owner only.</summary>
    public const string HostStop = "host.stop";

    /// <summary>
    /// Owner only: undo what the Host made on this machine, asked in full first (P8.4 contract 5; plan revision 124,
    /// design notes H3): every workspace and toolchain grant, every <c>ag1s.*</c> AppContainer profile and,
    /// with <c>purge</c>, the vault; then the Host stops.
    /// </summary>
    public const string HostUninstall = "host.uninstall";

    /// <summary>Starts a goal in a session: a turn whose prompt is the goal's statement (plan revision 43, G2).</summary>
    public const string GoalStart = "goal.start";

    /// <summary>Cancels a session's goal: it is abandoned (G2).</summary>
    public const string GoalCancel = "goal.cancel";

    /// <summary>The owner's answer to a goal's review: accepted or returned to the work. Owner only (plan revision 46, T3).</summary>
    public const string GoalReview = "goal.review";

    /// <summary>
    /// Resumes a session's stalled or paused goal, with new limits when its body gives them, and starts the turn that continues it. Owner
    /// only (plan revision 47, B9; row D-P8-115).
    /// </summary>
    public const string GoalResume = "goal.resume";

    /// <summary>
    /// Continues a session's already-executing or verifying goal after its prior turn was deliberately stopped. Owner only: unlike
    /// <see cref="GoalResume"/>, it neither changes a paused/stalled goal's state nor its limits.
    /// </summary>
    public const string GoalContinue = "goal.continue";

    /// <summary>Pauses a session's goal at once: its turn stops and nothing continues it until it is resumed. Owner only (row D-P8-115).</summary>
    public const string GoalPause = "goal.pause";

    /// <summary>
    /// The owner's message to a session's goal while the harness carries it on (2026-12-11): it starts the goal's next turn as the owner's
    /// words, and the answer comes once that turn has started. Refused when nothing carries the goal on, or when its turns end first;
    /// withdrawn when the request is cancelled first. Owner only.
    /// </summary>
    public const string GoalSay = "goal.say";

    /// <summary>Reviews the requests of a session's goal that never reported their usage. Owner only (plan revision 47, B10).</summary>
    public const string BudgetResolve = "budget.resolve";

    /// <summary>Owner only: undo one write or edit, asked of the owner who sends it (plan revision 50, U7).</summary>
    public const string OpUndo = "op.undo";

    /// <summary>Owner only: stores a secret in the vault (plan revision 90, C35); the answer is its status, never its value.</summary>
    public const string SecretSet = "secret.set";

    /// <summary>Whether a secret is stored, and its fingerprint (plan revision 90, C35). Open to <c>automation</c>.</summary>
    public const string SecretStatus = "secret.status";

    /// <summary>Owner only: removes a secret from the vault (plan revision 90, C35).</summary>
    public const string SecretDelete = "secret.delete";

    /// <summary>Owner only: registers an MCP server, asked of the owner who sends it (plan revision 110, mcp-P7.md C9).</summary>
    public const string McpRegister = "mcp.register";

    /// <summary>Every registered MCP server and its approved or drifted tools (plan revision 110, C9). Open to <c>automation</c>.</summary>
    public const string McpList = "mcp.list";

    /// <summary>Owner only: reads a server's catalog from a contained start, recording drift (plan revision 111, mcp-P7.md C10).</summary>
    public const string McpTools = "mcp.tools";

    /// <summary>Owner only: approves one tool's permission and effect, asked of the owner who sends it (plan revision 111, C10).</summary>
    public const string McpToolApprove = "mcp.tool.approve";

    /// <summary>Owner only: adds an MCP server, as <see cref="McpRegister"/> does, asked of the owner who sends it (audit 2026-12-02).</summary>
    public const string McpAdd = "mcp.add";

    /// <summary>Owner only: removes an MCP server, ending it wherever it runs (audit 2026-12-02).</summary>
    public const string McpRemove = "mcp.remove";

    /// <summary>Owner only: starts a server apart from any session and reports how it went (audit 2026-12-02).</summary>
    public const string McpTest = "mcp.test";

    /// <summary>Owner only: what a server's live instances wrote on stderr (audit 2026-12-02 T10).</summary>
    public const string McpStderr = "mcp.stderr";

    /// <summary>Event: an MCP server was added, removed, tested, had a tool approved, or changed state; the body is a <see cref="McpChangedBody"/> (2026-12-03).</summary>
    public const string McpChanged = "mcp.changed";

    /// <summary>Event: one journal event, in sequence order.</summary>
    public const string JournalEvent = "journal.event";

    /// <summary>Event: more text of the model's answer. Not durable; the journal holds the whole answer.</summary>
    public const string TurnText = "turn.text";

    /// <summary>Event: more of the model's reasoning (plan revision 74, C17). Not durable; the journal holds the whole response.</summary>
    public const string TurnThinking = "turn.thinking";

    /// <summary>Event: the server measured the request again (plan revision 75, C18). Not durable; a stored response keeps the latest.</summary>
    public const string TurnRate = "turn.rate";

    /// <summary>
    /// Event: the model's answer to the request so far is withdrawn, as the request is sent again after a failure (audit
    /// 2026-12-02, P13). A client clears the text and reasoning of the turn's current answer that it has shown; the attempt that
    /// follows sends it anew. Not durable; the journal holds <c>turn.response_discarded</c> and <c>turn.retry_scheduled</c>.
    /// </summary>
    public const string TurnRetry = "turn.retry";

    /// <summary>
    /// Event (D-P8-65): what the model is doing that <c>turn.text</c> and <c>turn.thinking</c> do not show: a request was sent and
    /// nothing has come back yet, or the model is writing a tool call, with its tool, how much it has written and what it is aimed
    /// at, at most four times a second for each call. Not durable and never journaled; <c>turn.retry</c> withdraws it. The body is a
    /// <see cref="TurnActivityBody"/>.
    /// </summary>
    public const string TurnActivity = "turn.activity";

    /// <summary>Event: a tool call of the model's answer began or ended. Not durable; the journal holds the operations.</summary>
    public const string TurnTool = "turn.tool";

    /// <summary>Event: a request of a session was answered and counted (the cost meter of 2026-12-03). Not durable.</summary>
    public const string UsageChanged = "usage.changed";

    /// <summary>Event: an action waits for this connection's answer.</summary>
    public const string ApprovalRequested = "approval.requested";

    /// <summary>Event: an approval no longer waits for an answer.</summary>
    public const string ApprovalClosed = "approval.closed";

    /// <summary>
    /// Event: how far the <c>workspace.grant</c> this connection asked for has come (audit 2026-12-02, C7). Sent to the asking
    /// connection only, while the grant runs; cancelling the request rolls the grant back.
    /// </summary>
    public const string WorkspaceGrantProgress = "workspace.grant.progress";

    /// <summary>Event: text events were dropped for a slow subscriber; durable events continue from the sequence given.</summary>
    public const string Resync = "resync";

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } = [AgentMethods.Set, ApprovalAnswer, WorkspaceGrant, WorkspaceRevoke, PolicySet, HostStop, HostUninstall, GoalReview, GoalResume, GoalContinue, GoalPause, GoalSay, TurnSteer, BudgetResolve, OpUndo, SecretSet, SecretDelete, McpRegister, McpTools, McpToolApprove, McpAdd, McpRemove, McpTest, McpStderr, ModelSet, ModelAdd, ModelRemove, ModelShow, ContextMethods.ModeSet, ProviderList, ProviderSetKey, ProviderRemoveKey, ProviderCheck, ToolchainGrant, ToolchainRevoke, UsageLimitSet, SessionMethods.Delete, SessionMethods.Events, SessionMethods.Attend, SiteIconMethods.Read, WebMethods.SettingsSet, ImageMethods.Read, ImageMethods.Prepare, ImageMethods.Stage, ImageMethods.Render];

    /// <summary>The methods of later phases, answered as unavailable.</summary>
    public static IReadOnlyList<string> NotYetAvailable { get; } = [];
}
