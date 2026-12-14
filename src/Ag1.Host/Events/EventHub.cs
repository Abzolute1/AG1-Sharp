using System.Collections.Concurrent;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Kernel;
using Ag1.Kernel.Context.Working;

namespace Ag1.Host.Events;

/// <summary>
/// Tells subscribers what happens (design spec §7.1 CO-5). Durable events are not sent through here: a
/// subscriber is only told that the journal has grown. What is sent through here is the model's text as it
/// arrives, which is not durable and may be dropped for a subscriber that does not keep up.
/// </summary>
internal sealed class EventHub : ISessionObserver
{
    private readonly Lock _gate = new();
    private readonly List<Subscription> _subscriptions = [];
    private readonly ConcurrentDictionary<SessionId, ContextViewState> _views = new();
    private long _head;

    public EventHub(long head) => _head = head;

    /// <summary>The highest sequence number known to be committed.</summary>
    public long Head => Interlocked.Read(ref _head);

    /// <summary>Notes that the journal has grown to <paramref name="seq"/> and wakes every subscriber.</summary>
    public void Advance(long seq)
    {
        long seen = Interlocked.Read(ref _head);
        while (seq > seen)
        {
            long before = Interlocked.CompareExchange(ref _head, seq, seen);
            if (before == seen)
            {
                break;
            }

            seen = before;
        }

        foreach (Subscription subscription in Current())
        {
            subscription.Wake();
        }
    }

    public void Add(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }
    }

    public void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }
    }

    /// <inheritdoc />
    public void OnAssistantText(SessionId sessionId, TurnId turnId, string text) =>
        Offer(UiMethods.TurnText, static state => IpcBody.Encode(new TurnTextBody(state.sessionId, state.turnId, state.text)), (sessionId, turnId, text));

    /// <inheritdoc />
    public void OnAssistantThinking(SessionId sessionId, TurnId turnId, string text) =>
        Offer(UiMethods.TurnThinking, static state => IpcBody.Encode(new TurnTextBody(state.sessionId, state.turnId, state.text)), (sessionId, turnId, text));

    /// <inheritdoc />
    public void OnModelTiming(SessionId sessionId, TurnId turnId, Timing timing) =>
        Offer(UiMethods.TurnRate, static state => IpcBody.Encode(new TurnRateBody(state.sessionId, state.turnId, state.timing.PromptTokens, state.timing.PromptMicros, state.timing.Generated, state.timing.GeneratedMicros)), (sessionId, turnId, timing));

    /// <inheritdoc />
    public void OnRetry(SessionId sessionId, TurnId turnId, int attempt, long delayMs) =>
        Offer(UiMethods.TurnRetry, static state => IpcBody.Encode(new TurnRetryBody(state.sessionId, state.turnId, state.attempt, state.delayMs)), (sessionId, turnId, attempt, delayMs));

    /// <inheritdoc />
    public void OnActivity(SessionId sessionId, TurnId turnId, TurnActivity activity) =>
        Offer(UiMethods.TurnActivity, static state => IpcBody.Encode(Activity(state.sessionId, state.turnId, state.activity)), (sessionId, turnId, activity));

    /// <summary>
    /// The body of <c>turn.activity</c> for <paramref name="activity"/>: a draft's members only for a draft, its target cut to the most a body
    /// carries; the prompt's progress only for <c>reading</c>.
    /// </summary>
    internal static TurnActivityBody Activity(SessionId sessionId, TurnId turnId, TurnActivity activity) => activity.State switch
    {
        TurnActivityStates.Drafting => new TurnActivityBody(sessionId, turnId, activity.State, activity.Tool, activity.Call, activity.Chars, activity.Target is { Length: > TurnActivityBody.MaxTarget } cut ? cut[..TurnActivityBody.MaxTarget] : activity.Target),
        TurnActivityStates.Reading => new TurnActivityBody(sessionId, turnId, activity.State, Processed: activity.Processed, Total: activity.Total),
        _ => new TurnActivityBody(sessionId, turnId, activity.State),
    };

    /// <inheritdoc />
    public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary) => OnToolCall(sessionId, turnId, tool, summary, null);

    /// <inheritdoc />
    public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary, string? description) =>
        Offer(UiMethods.TurnTool, static state => IpcBody.Encode(new TurnToolBody(state.sessionId, state.turnId, state.tool, "started", state.summary) { Description = state.description }), (sessionId, turnId, tool, summary, description));

    /// <inheritdoc />
    public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed, IReadOnlyList<WebPageSource> sources) =>
        Offer(UiMethods.TurnTool, static state => IpcBody.Encode(new TurnToolBody(state.sessionId, state.turnId, state.tool, state.failed ? "failed" : "done", Sources: state.sources.Count == 0 ? null : state.sources)), (sessionId, turnId, tool, failed, sources));

    /// <inheritdoc />
    public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed) =>
        Offer(UiMethods.TurnTool, static state => IpcBody.Encode(new TurnToolBody(state.sessionId, state.turnId, state.tool, state.failed ? "failed" : "done")), (sessionId, turnId, tool, failed));

    /// <inheritdoc />
    public void OnUltra(SessionId sessionId, TurnId turnId, UltraNotice notice) =>
        Offer(AgentMethods.TurnUltra, static state => IpcBody.Encode(new TurnUltraBody(state.sessionId, state.turnId, state.notice.Phase, state.notice.Text, state.notice.Agents, state.notice.Limit, state.notice.Item, state.notice.Verified, state.notice.Items)), (sessionId, turnId, notice));

    /// <summary>Tells every subscriber that agents settings changed (parallel subagents of 2026-12-03).</summary>
    public void SettingsChanged(SessionSettingsBody settings) =>
        Offer(AgentMethods.Changed, static state => IpcBody.Encode(state), settings);

    /// <summary>
    /// A request was compiled (context pass 2B): the session's context view is brought up to date and sent as <c>context.updated</c>. A
    /// session the Host has not folded yet starts from this compile; <c>context.read</c> folds the journal and hands its view over.
    /// </summary>
    public void OnContextCompiled(SessionId sessionId, ContextCompiled compiled, ContextRebased? rebased)
    {
        ContextViewState view = _views.GetOrAdd(sessionId, static _ => new ContextViewState());
        ContextViewBody body;
        lock (view)
        {
            if (rebased is not null)
            {
                view.Apply(rebased);
            }

            view.Apply(compiled);
            body = view.Body(sessionId);
        }

        Offer(ContextMethods.Updated, static state => IpcBody.Encode(state), body);
    }

    /// <summary>Keeps <paramref name="view"/>, folded from the journal, as the session's view when the hub has none yet.</summary>
    public void Adopt(SessionId sessionId, ContextViewState view) => _views.TryAdd(sessionId, view);

    /// <summary>A working-memory setting changed (context pass 2B): sent as <c>context.mode.changed</c>.</summary>
    public void OnContextMode(ContextModeBody body) => Offer(ContextMethods.ModeChanged, static state => IpcBody.Encode(state), body);

    /// <summary>Tells every subscriber that the owner's labels of a session changed, or that it was deleted (desktop of 2026-12-03).</summary>
    public void OnSessionChanged(SessionId sessionId, bool deleted) =>
        Offer(SessionMethods.Changed, static state => IpcBody.Encode(new SessionChangedBody(state.sessionId, state.deleted ? true : null)), (sessionId, deleted));

    /// <summary>Tells every subscriber that an MCP server changed (2026-12-03): sent as <c>mcp.changed</c>; a client reads <c>mcp.list</c> again.</summary>
    public void OnMcpChanged(string server, string change) =>
        Offer(UiMethods.McpChanged, static state => IpcBody.Encode(new McpChangedBody(state.server, state.change)), (server, change));

    /// <summary>Tells every subscriber that the MCP catalog was read again, or failed to be (2026-12-03). Not durable.</summary>
    public void OnCatalogChanged(McpCatalogSourceBody source) =>
        Offer(McpCatalogMethods.Changed, static body => IpcBody.Encode(body), source);

    /// <summary>Tells every subscriber that the GitHub connection or its access table changed (2026-12-03). Not durable.</summary>
    public void OnGitHubChanged(string change) =>
        Offer(GitHubMethods.Changed, static state => IpcBody.Encode(new GitHubChangedBody(state)), change);

    /// <summary>Tells every subscriber where a download is (owner's decisions of 2026-12-03). Not durable: each report is whole, so a dropped one is made good by the next.</summary>
    public void OnDownload(DownloadBody download) =>
        Offer(LocalMethods.DownloadProgress, static body => IpcBody.Encode(body), download);

    /// <summary>Tells every subscriber of a site a web tool contacts, as it is contacted and as that ends (2026-12-03). Not durable.</summary>
    public void OnWebSite(WebSiteBody site) =>
        Offer(WebMethods.Site, static body => IpcBody.Encode(body), site);

    /// <summary>The names a person reads for the model and provider of a <c>usage.changed</c>; the shipped catalog's until the Host sets its own.</summary>
    public Metering.UsageNames? UsageNames { get; set; }

    /// <inheritdoc />
    public void OnUsage(SessionId sessionId, ModelUsageRecorded usage) =>
        Offer(UiMethods.UsageChanged, static state => IpcBody.Encode(Metering.UsageReport.Changed(state.sessionId, state.usage, state.names)), (sessionId, usage, names: UsageNames));

    /// <summary>The Host's log, which keeps one line of each turn that failed (2026-12-13); none until the Host sets it.</summary>
    public Logging.HostLog Log { get; set; } = Logging.HostLog.None;

    /// <summary>
    /// A turn failed (2026-12-13): one line of the Host's log with the turn, its session and its code, and the exception's type, message (cut)
    /// and stack, an error for a defect of the harness and a warning for any other code. The sentence the person is shown is not logged: it
    /// may quote a provider's words, which the turn's result carries.
    /// </summary>
    public void OnTurnFailed(SessionId sessionId, TurnId turnId, Ag1.Domain.Errors.ErrorCode code, string said, Exception cause)
    {
        string line = $"turn {turnId} of session {sessionId} failed with {code.Value}";
        if (code == Ag1.Domain.Errors.ErrorCodes.Unspecified)
        {
            Log.Error("turn", line + ": a defect of the harness", cause);
        }
        else
        {
            Log.Warn("turn", line, cause);
        }
    }

    /// <summary>Queues an event that is not durable for every subscriber. Nothing is encoded when nobody listens.</summary>
    private void Offer<TState>(string method, Func<TState, JsonElement> encode, TState state)
    {
        Subscription[] subscriptions = Current();
        if (subscriptions.Length == 0)
        {
            return;
        }

        JsonElement body = encode(state);
        foreach (Subscription subscription in subscriptions)
        {
            subscription.Offer(method, body);
        }
    }

    private Subscription[] Current()
    {
        lock (_gate)
        {
            return [.. _subscriptions];
        }
    }
}
