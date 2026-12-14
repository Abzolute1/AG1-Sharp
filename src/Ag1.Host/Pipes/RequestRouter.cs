using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Host.Control;
using Ag1.Host.Events;
using Ag1.Host.Logging;
using Ag1.Host.Sessions;
using Ag1.Journal;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Host.Pipes;

/// <summary>
/// Answers the methods a UI client may send (design spec §7.5). The role is checked here, immediately
/// before the method does anything: an automation connection can never answer an approval, grant or revoke a
/// workspace, change the policy or stop the Host.
/// </summary>
internal sealed class RequestRouter
{
    private const int MaxEventsPerRead = 1_024;
    private const int MaxErrorMessage = 2_048;

    private readonly HostOptions _options;
    private readonly SessionDirectory _sessions;
    private readonly IWorkspaceGrantStore _grants;
    private readonly IJournalWriter _writer;
    private readonly JournalReader _reader;
    private readonly EventHub _hub;
    private readonly Action _stop;
    private readonly HostControl _control;
    private readonly ControlRequests _requests;
    private readonly AccessRequests _access;
    private readonly ConversationReader _conversations;
    private readonly TaskReader _tasks;
    private readonly ContextReader _context;
    private readonly WorkReader _work;
    private readonly OutputReader _outputs;
    private readonly SecretMethods _secrets;
    private readonly McpMethods _mcp;
    private readonly ToolchainMethods _toolchains;
    private readonly Control.UninstallRequest _uninstall;
    private readonly Func<JournalStatus> _journal;
    private readonly SessionRequests _sessionRequests;
    private readonly GoalDecisions _decisions;
    private readonly Providers.ModelMethods? _models;
    private readonly Providers.ProviderMethods? _providers;
    private readonly Agents.SessionSettingsMethods? _settings;
    private readonly Metering.UsageLedger? _usage;
    private readonly Images.ImageReads _images;

    public RequestRouter(
        HostOptions options, SessionDirectory sessions, IWorkspaceGrantStore grants, IJournalWriter writer, JournalReader reader, HostControl control, IIdSource ids, EventHub hub, Action stop, Func<WorkspaceId, CancellationToken, Task> revoke, ConversationReader conversations, ISecretStore secrets, Ag1.Host.Mcp.McpCatalog mcp, Control.UninstallRequest uninstall, Func<JournalStatus> journal, HostLog log)
    {
        _options = options;
        _sessions = sessions;
        _grants = grants;
        _writer = writer;
        _reader = reader;
        _hub = hub;
        _stop = stop;
        _control = control;
        _requests = new ControlRequests(control, grants, reader, sessions, ids, revoke);
        _decisions = new GoalDecisions(sessions, control, reader, log);
        _access = new AccessRequests(control, grants, reader);
        _conversations = conversations;
        _tasks = new TaskReader(reader) { Goals = new GoalReader(reader, sessions.Time) { Running = sessions.Turns.IsRunning } };
        sessions.Turns.Settled = session => hub.OnSessionChanged(session, deleted: false);
        _context = new ContextReader(reader, hub) { Models = sessions.Models?.Catalog };
        sessions.Working?.OnChanged = hub.OnContextMode;
        _work = new WorkReader(reader, conversations);
        _outputs = new OutputReader(reader, conversations, () => Preview);
        _secrets = new SecretMethods(secrets, new SecretRequests(control, reader, secrets), reader, hub);
        _mcp = new McpMethods(new McpRequests(control, reader), reader, mcp);
        _toolchains = new ToolchainMethods(new ToolchainRequests(control, grants, reader, ids), grants);
        _uninstall = uninstall;
        _journal = journal;
        _sessionRequests = new SessionRequests(sessions, conversations.Facts, hub, new SessionLabels(options.DataDirectory), new RetentionPlanner(options.DataDirectory), grants);
        _models = sessions.Models is { } models ? new Providers.ModelMethods(models, reader) : null;
        _settings = sessions.Models is { Agents: { } agents } chosen ? new Agents.SessionSettingsMethods(chosen, agents, sessions, reader, hub) : null;
        _sessionRequests.Agents = _settings is { } settings ? settings.Describe : null;
        _sessionRequests.Files = new PromptFiles(grants.FindAsync, reader, options.HomeDirectory)
        {
            Images = new Images.PromptImages(sessions.Blobs),
            Blind = sessions.Models is { } seeing ? session => Images.ImageReads.Blind(seeing.Catalog, session) : null,
        };
        _images = new Images.ImageReads(sessions.Blobs);
        _usage = sessions.Usage;
        _providers = sessions.Models is { Catalog.Directory: { Staging: { } staging } directory } owned
            ? new Providers.ProviderMethods(owned, directory, staging, secrets, async token => hub.Advance((await reader.GetHeadAsync(token).ConfigureAwait(false)).Seq.Value))
            : null;
    }

    /// <summary>The folder of the Host's log, which <c>host.logs</c> answers with (audit 2026-12-02, P4); null for a Host without one.</summary>
    public string? LogDirectory { get; init; }

    /// <summary>The sites' icons a client asks for (audit of 2026-12-03); null for a Host composed without them.</summary>
    public Web.SiteIcons? Icons { get; init; }

    /// <summary>The user's web search choices (2026-12-03), for <c>web.settings.get</c> and <c>web.settings.set</c>.</summary>
    public Web.WebSettings? Web { get; init; }

    /// <summary>The MCP catalog's and GitHub's methods (2026-12-03); null for a Host composed without them.</summary>
    public ConnectionMethods? Connections { get; init; }

    /// <summary>The local-model methods (owner's decisions of 2026-12-03); null for a Host composed without them.</summary>
    public LocalModels.LocalModelMethods? Local { get; init; }

    /// <summary>The preview's methods (P9.0, revision 167); null for a Host composed without them.</summary>
    public Preview.PreviewRequests? Preview { get; init; }

    /// <summary>How much room Windows has left for new sandboxes, for <c>host.status</c> (2026-12-03); null for a Host composed without it.</summary>
    public Func<CancellationToken, Task<HostSandboxesBody>>? Sandboxes { get; init; }

    /// <summary>Answers one request with the body of its response.</summary>
    /// <exception cref="FrameProtocolException">The method is not one of this protocol, or its body does not match.</exception>
    /// <exception cref="Ag1Exception">The request was understood and refused or failed.</exception>
    public async Task<JsonElement> DispatchAsync(ClientConnection from, Envelope request, CancellationToken cancellationToken)
    {
        string method = request.Method ?? string.Empty;
        if ((UiMethods.OwnerOnly.Contains(method, StringComparer.Ordinal) || LocalMethods.OwnerOnly.Contains(method, StringComparer.Ordinal) || ConnectionMethods.IsOwnerOnly(method) || PreviewMethods.OwnerOnly.Contains(method, StringComparer.Ordinal) || OutputMethods.OwnerOnly.Contains(method, StringComparer.Ordinal) || MemoryRequests.OwnerOnly(method)) && !from.IsOwner)
        {
            throw NotOwner(from, method);
        }

        if (UiMethods.NotYetAvailable.Contains(method, StringComparer.Ordinal))
        {
            throw new Ag1Exception(ErrorCodes.MethodUnavailable, $"'{method}' is not available in this build.");
        }

        if (SessionRequests.Handles(method))
        {
            return await _sessionRequests.DispatchAsync(from, method, request, cancellationToken).ConfigureAwait(false);
        }

        if (LocalMethods.All.Contains(method, StringComparer.Ordinal))
        {
            return await (Local ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without local models.")).DispatchAsync(method, request, cancellationToken).ConfigureAwait(false);
        }

        if (ConnectionMethods.Handles(method))
        {
            return await (Connections ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without the MCP catalog and GitHub.")).DispatchAsync(from, method, request.Body, stop => _access.HomeAsync(from, _options.HomeDirectory, (home, token) => _requests.GrantAsync(from, home, token), stop), cancellationToken).ConfigureAwait(false);
        }

        return method switch
        {
            UiMethods.SessionCreate or UiMethods.SessionResume or SessionMethods.Attend or UiMethods.SessionClose or UiMethods.ApprovalAnswer or UiMethods.GoalCancel or AccessMethods.SessionModeSet =>
                await SessionAsync(from, method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.GoalReview or UiMethods.GoalResume or UiMethods.GoalContinue or UiMethods.GoalPause or UiMethods.GoalSay or UiMethods.BudgetResolve or UiMethods.OpUndo =>
                await _decisions.DispatchAsync(from, method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.WorkspaceGrant or UiMethods.WorkspaceRevoke or UiMethods.WorkspaceList or UiMethods.PolicyGet or UiMethods.PolicySet =>
                await ControlAsync(from, method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.JournalRead or SessionMethods.Events => await ReadJournalAsync(method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.ConversationRead => IpcBody.Encode(await _conversations.ReadAsync(IpcBody.Decode<ConversationReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ConversationResult => IpcBody.Encode(await _conversations.Results.ReadAsync(IpcBody.Decode<CallResultReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.TaskRead or UiMethods.GoalRead => await _tasks.DispatchAsync(method, request.Body, cancellationToken).ConfigureAwait(false),
            ContextMethods.Read => IpcBody.Encode(await _context.ReadAsync(IpcBody.Decode<ContextReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            ContextMethods.ModeRead => IpcBody.Encode(await _context.ModeAsync(Working(), IpcBody.Decode<ContextModeReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            ContextMethods.ModeSet => IpcBody.Encode(Working().Set(IpcBody.Decode<ContextModeSetBody>(request.Body))),
            UiMethods.ReviewRead => IpcBody.Encode(await _conversations.Reviews.ReadAsync(IpcBody.Decode<ReviewReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.PlanRead => IpcBody.Encode(await _conversations.Plans.ReadAsync(IpcBody.Decode<PlanReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.WorkStop => IpcBody.Encode(await StopWorkAsync(IpcBody.Decode<WorkStopBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.WorkRead or OutputMethods.Read or OutputMethods.Open => await WorkAsync(method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.SecretSet => IpcBody.Encode(await _secrets.SetAsync(from, IpcBody.Decode<SecretSetBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.SecretStatus => IpcBody.Encode(await _secrets.StatusAsync(IpcBody.Decode<SecretRefBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.SecretDelete => IpcBody.Encode(await _secrets.DeleteAsync(from, IpcBody.Decode<SecretRefBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.McpRegister or UiMethods.McpAdd => IpcBody.Encode(await _mcp.RegisterAsync(from, IpcBody.Decode<McpRegisterBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.McpRemove => IpcBody.Encode(await _mcp.RemoveAsync(IpcBody.Decode<McpRemoveBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.McpTest => IpcBody.Encode(await _mcp.TestAsync(IpcBody.Decode<McpTestBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.McpStderr => IpcBody.Encode(_mcp.Stderr(IpcBody.Decode<McpStderrBody>(request.Body))),
            UiMethods.McpList => IpcBody.Encode(await _mcp.ListAsync(cancellationToken).ConfigureAwait(false)),
            UiMethods.McpTools => IpcBody.Encode(await _mcp.ToolsAsync(IpcBody.Decode<McpToolsBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.McpToolApprove => IpcBody.Encode(await _mcp.ApproveToolAsync(from, IpcBody.Decode<McpToolApproveBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ToolchainList or UiMethods.ToolchainDetect or UiMethods.ToolchainGrant or UiMethods.ToolchainRevoke => await _toolchains.DispatchAsync(from, method, request, cancellationToken).ConfigureAwait(false),
            PreviewMethods.Attach or PreviewMethods.Answer or PreviewMethods.Site or PreviewMethods.Board or PreviewMethods.BoardSave => await (Preview ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host shows no previews.")).DispatchAsync(from, method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.ModelList => IpcBody.Encode(await Models().ListAsync(IpcBody.Decode<ModelListRequestBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ModelSet => IpcBody.Encode(await Models().SetAsync(IpcBody.Decode<ModelSetBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ModelAdd => IpcBody.Encode(await Models().AddAsync(IpcBody.Decode<ModelAddBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ModelRemove => IpcBody.Encode(await Models().RemoveAsync(IpcBody.Decode<ModelRemoveBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ModelShow => IpcBody.Encode(await Models().ShowAsync(IpcBody.Decode<ModelShowBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            AgentMethods.Read => IpcBody.Encode(await Settings().ReadAsync(IpcBody.Decode<SessionSettingsReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            AgentMethods.Set => IpcBody.Encode(await Settings().SetAsync(IpcBody.Decode<SessionSettingsSetBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ProviderList => IpcBody.Encode(await Providers().ListAsync(cancellationToken).ConfigureAwait(false)),
            UiMethods.ProviderSetKey => IpcBody.Encode(await Providers().SetKeyAsync(IpcBody.Decode<ProviderSetKeyBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ProviderRemoveKey => IpcBody.Encode(await Providers().RemoveKeyAsync(IpcBody.Decode<ProviderRefBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.ProviderCheck => IpcBody.Encode(await Providers().CheckAsync(IpcBody.Decode<ProviderRefBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.UsageRead => IpcBody.Encode(await Usage().ReadAsync(IpcBody.Decode<UsageReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.UsageLimitRead => IpcBody.Encode(await Usage().LimitsAsync(cancellationToken).ConfigureAwait(false)),
            UiMethods.UsageLimitSet => IpcBody.Encode(await Usage().SetLimitsAsync(IpcBody.Decode<UsageLimitSetBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            UiMethods.EventsSubscribe => await SubscribeAsync(from, request).ConfigureAwait(false),
            UiMethods.HostStatus => IpcBody.Encode(await StatusAsync(from, IpcBody.Decode<HostStatusRequestBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            SiteIconMethods.Read or ImageMethods.Read or WebMethods.SettingsGet or WebMethods.SettingsSet => await WebAsync(method, request, cancellationToken).ConfigureAwait(false),
            UiMethods.HostLogs => IpcBody.Encode(new HostLogsBody(LogDirectory ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host keeps no log."))),
            UiMethods.HostStop => Stop(),
            UiMethods.HostUninstall => IpcBody.Encode(await _uninstall.RunAsync(from, IpcBody.Decode<HostUninstallBody>(request.Body), cancellationToken).ConfigureAwait(false)),
            _ => await MemoryRequests.DispatchAsync(_sessions, _writer, _reader, method, request, cancellationToken).ConfigureAwait(false),
        };
    }

    private static JsonElement Done() => IpcBody.Encode(new EmptyBody());

    /// <summary>
    /// The Host's status, with why its journal does not write when it does not (audit J1, J4), and for an owner who asks, the first-run
    /// facts a client chooses its first screen by (first-run data of 2026-12-03).
    /// </summary>
    private async Task<HostStatusBody> StatusAsync(ClientConnection from, HostStatusRequestBody asked, CancellationToken cancellationToken)
    {
        JournalStatus journal = _journal();
        HostSetupBody? setup = asked.Setup == true && from.IsOwner ? await SetupFacts.ReadAsync(_models, _providers, _grants, cancellationToken).ConfigureAwait(false) : null;
        HostSandboxesBody? sandboxes = Sandboxes is { } read ? await read(cancellationToken).ConfigureAwait(false) : null;
        return new HostStatusBody(_options.BuildId, Environment.ProcessId, from.Role, _writer.Epoch.Value, _hub.Head, _sessions.Count, _options.Offline, from.RoleReason, journal.State, journal.Code?.Value, journal.Detail, setup, sandboxes, Preview?.Broker.HasPane ?? false);
    }

    /// <summary>The provider methods (provider setup of 2026-12-03); a Host composed without models has none.</summary>
    private Providers.ProviderMethods Providers() =>
        _providers ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without providers.");

    /// <summary>The agents settings (parallel subagents of 2026-12-03); a Host composed without models has none.</summary>
    private Agents.SessionSettingsMethods Settings() =>
        _settings ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without agents settings.");

    /// <summary>The working-memory settings (context pass 2B); a Host composed without them has none.</summary>
    private Sessions.WorkingSettings Working() =>
        _sessions.Working ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without working-memory settings.");

    /// <summary>The model methods (audit 2026-12-02, P1); a Host composed without models has none.</summary>
    private Providers.ModelMethods Models() =>
        _models ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without models.");

    private Metering.UsageLedger Usage() =>
        _usage ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without the cost meter.");

    /// <summary>
    /// The body of a turn's result: a failure's words pass the redactor once more here, at the boundary, and are cut at 2,048
    /// characters (P3); the provider's own part of them was cleaned and cut at 512 where it was read.
    /// </summary>
    internal static TurnResultBody ResultBody(TurnResult result) => new(
        result.TurnId,
        result.Outcome,
        result.Requests,
        result.FinalText,
        result.BlockedOnApproval,
        result.Error?.Value,
        result.ErrorMessage is { Length: > 0 } said ? Ag1.Domain.Secrets.Redactor.Shared.Redact(said.Length > MaxErrorMessage ? said[..MaxErrorMessage] : said) : null);

    /// <summary>Stops one worker (C34) or background task (C39) at once.</summary>
    /// <summary>The web methods (2026-12-03): a site's icon, and the user's web search choices.</summary>
    private async Task<JsonElement> WebAsync(string method, Envelope request, CancellationToken cancellationToken)
    {
        if (string.Equals(method, ImageMethods.Read, StringComparison.Ordinal))
        {
            return IpcBody.Encode(await _images.ReadAsync(IpcBody.Decode<ImageReadBody>(request.Body), cancellationToken).ConfigureAwait(false));
        }

        if (string.Equals(method, SiteIconMethods.Read, StringComparison.Ordinal))
        {
            return IpcBody.Encode(await (Icons ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host fetches no site icons.")).ReadAsync(IpcBody.Decode<SiteIconBody>(request.Body).Host, cancellationToken).ConfigureAwait(false));
        }

        Web.WebSettings web = Web ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host has no web search settings.");
        return IpcBody.Encode(string.Equals(method, WebMethods.SettingsGet, StringComparison.Ordinal)
            ? await web.ReadAsync(cancellationToken).ConfigureAwait(false)
            : await web.SetAsync(IpcBody.Decode<WebSettingsSetBody>(request.Body), cancellationToken).ConfigureAwait(false));
    }

    /// <summary><c>work.read</c>, and what the session produced (row D-P8-118): <c>outputs.read</c> and the owner's <c>outputs.open</c>.</summary>
    private async Task<JsonElement> WorkAsync(string method, Envelope request, CancellationToken cancellationToken) => method switch
    {
        OutputMethods.Read => IpcBody.Encode(await _outputs.ReadAsync(IpcBody.Decode<OutputsReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
        OutputMethods.Open => IpcBody.Encode(await _outputs.OpenAsync(IpcBody.Decode<OutputOpenBody>(request.Body), cancellationToken).ConfigureAwait(false)),
        _ => IpcBody.Encode(await _work.ReadAsync(IpcBody.Decode<WorkReadBody>(request.Body), cancellationToken).ConfigureAwait(false)),
    };

    private async Task<WorkStopResultBody> StopWorkAsync(WorkStopBody stop, CancellationToken cancellationToken) => stop.Kind switch
    {
        WorkKinds.Worker => new WorkStopResultBody(_sessions.StopChild(stop.SessionId, SubagentId.Parse(stop.Id))),
        WorkKinds.Task => new WorkStopResultBody(await StopTaskAsync(stop.SessionId, JobId.Parse(stop.Id), cancellationToken).ConfigureAwait(false)),
        _ => throw new MalformedValueException(ErrorCodes.TextMalformed, $"The kind of work is {WorkKinds.Worker} or {WorkKinds.Task}."),
    };

    /// <summary>A task is stopped only while the journal records it as running; one that has ended is answered false.</summary>
    private async Task<bool> StopTaskAsync(SessionId sessionId, JobId job, CancellationToken cancellationToken)
    {
        string id = TypedId.Format(job);
        WorkBody work = await _work.ReadAsync(new WorkReadBody(sessionId), cancellationToken).ConfigureAwait(false);
        return work.Tasks.Any(task => string.Equals(task.Id, id, StringComparison.Ordinal) && string.Equals(task.State, WorkStates.Running, StringComparison.Ordinal))
            && await _sessions.StopJobAsync(sessionId, job).ConfigureAwait(false);
    }

    private static SessionInfoBody Describe(SessionSummary summary) =>
        new(summary.SessionId, summary.WorkspaceId, UiMessages.StateName(summary.State), summary.Tainted, summary.Mode is { } mode ? UiMessages.ModeName(mode) : null);

    private async Task<JsonElement> SessionAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        switch (method)
        {
            case UiMethods.SessionCreate:
                SessionCreateBody create = IpcBody.Decode<SessionCreateBody>(request.Body);

                // A chat with no folder works in the Host's own folder, granted the first time it is needed (2026-12-03).
                WorkspaceId workspace = create.WorkspaceId ?? await _access.HomeAsync(from, _options.HomeDirectory, (home, stop) => _requests.GrantAsync(from, home, stop), cancellationToken).ConfigureAwait(false);
                SessionStart start = create.Mode is { } mode
                    ? await _requests.SessionStartAsync(from, workspace, ControlRequests.ModeOf(mode), cancellationToken).ConfigureAwait(false)
                    : new SessionStart();
                return await AttendAsync(from, await _sessions.CreateAsync(workspace, create.Transcript, start, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            case AccessMethods.SessionModeSet:
                SessionModeSetBody level = IpcBody.Decode<SessionModeSetBody>(request.Body);
                _sessionRequests.RequireNotDeleted(level.SessionId);
                SessionInfoBody leveled = await _access.SetModeAsync(from, level.SessionId, level.Mode is { } named ? ControlRequests.ModeOf(named) : null, cancellationToken).ConfigureAwait(false);

                // Every window's list shows the level, as it shows the owner's labels (session.changed).
                _hub.OnSessionChanged(level.SessionId, deleted: false);
                return IpcBody.Encode(leveled);
            case UiMethods.SessionResume:
                SessionId resumed = IpcBody.Decode<SessionRefBody>(request.Body).SessionId;
                _sessionRequests.RequireNotDeleted(resumed);
                return await AttendAsync(from, await _sessions.ResumeAsync(resumed, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            case SessionMethods.Attend:
                await _sessionRequests.AttendAsync(from, IpcBody.Decode<SessionRefBody>(request.Body).SessionId, cancellationToken).ConfigureAwait(false);
                return Done();
            case UiMethods.SessionClose:
                await _sessions.CloseAsync(IpcBody.Decode<SessionRefBody>(request.Body).SessionId, cancellationToken).ConfigureAwait(false);
                return Done();
            case UiMethods.GoalCancel:
                GoalCancelBody cancel = IpcBody.Decode<GoalCancelBody>(request.Body);
                SessionEntry cancelling = await _sessions.LoadAsync(cancel.SessionId, cancellationToken).ConfigureAwait(false);
                await cancelling.Actor.CancelGoalAsync(cancel.Reason, cancellationToken).ConfigureAwait(false);
                return Done();
            default:
                // A host-control question is answered by the connection it was asked of; any other, by a session's.
                ApprovalAnswerBody answer = IpcBody.Decode<ApprovalAnswerBody>(request.Body);
                return IpcBody.Encode(new ApprovalAnswerResultBody(_control.TryAnswer(from, answer) ?? _sessions.TryAnswer(from, answer)));
        }
    }

    /// <summary>
    /// Lets the connection attend a session, so that an owner can be asked for its approvals, and describes the session, with the project
    /// instructions its next turn gives the model (2026-12-10).
    /// </summary>
    private async Task<JsonElement> AttendAsync(ClientConnection from, SessionEntry entry)
    {
        entry.Presenter.Attach(from);
        SessionInfoBody described = Describe(await entry.Actor.DescribeAsync().ConfigureAwait(false));
        InstructionsRead? instructions = await _sessions.Instructions.ReadAsync(described.SessionId, CancellationToken.None).ConfigureAwait(false);
        return IpcBody.Encode(described with { Instructions = instructions?.Body });
    }

    /// <summary>The workspace and policy methods; the three that change something ask the owner first (revision 19, S-P3-28).</summary>
    private async Task<JsonElement> ControlAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        switch (method)
        {
            case UiMethods.WorkspaceGrant:
                return IpcBody.Encode(await _requests.GrantAsync(from, IpcBody.Decode<WorkspaceGrantBody>(request.Body).Path, cancellationToken).ConfigureAwait(false));
            case UiMethods.WorkspaceRevoke:
                await _requests.RevokeAsync(from, IpcBody.Decode<WorkspaceRefBody>(request.Body).WorkspaceId, cancellationToken).ConfigureAwait(false);
                return Done();
            case UiMethods.WorkspaceList:
                IReadOnlyList<WorkspaceGrant> grants = await _grants.ListAsync(cancellationToken).ConfigureAwait(false);
                IReadOnlyList<Ag1.Journal.Rows.ToolchainGrantRow> toolchains = await _reader.ListActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
                return IpcBody.Encode(new WorkspaceListBody(
                    [.. grants.Select(static one => new WorkspaceInfoBody(one.WorkspaceId, one.RootPath))],
                    toolchains.Count == 0 ? null : [.. toolchains.Select(static grant => grant.Path).Distinct(StringComparer.OrdinalIgnoreCase)]));
            case UiMethods.PolicyGet:
                return IpcBody.Encode(UiMessages.ToBody(await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false)));
            default:
                return IpcBody.Encode(await _requests.SetPolicyAsync(from, IpcBody.Decode<PolicySetBody>(request.Body), cancellationToken).ConfigureAwait(false));
        }
    }

    private async Task<JsonElement> ReadJournalAsync(JournalReadBody read, CancellationToken cancellationToken)
    {
        IReadOnlyList<JournalEvent> events = await _reader.ReadAsync(new Seq(Math.Max(1, read.FromSeq)), Math.Clamp(read.Max, 1, MaxEventsPerRead), cancellationToken).ConfigureAwait(false);
        return IpcBody.Encode(new JournalReadResultBody([.. events.Select(Subscription.ToBody)], _hub.Head));
    }

    /// <summary>
    /// <c>session.events</c> (2026-12-10): a page of one session's events in stream order, read from its stream alone; refused for a
    /// session the journal does not have. It writes nothing.
    /// </summary>
    internal static async Task<SessionEventsBody> ReadSessionEventsAsync(JournalReader reader, SessionEventsReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.AfterStreamSeq < 0 || read.Max is < 1 or > SessionEventsBody.MostEvents)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"A page of a session's events starts after position 0 or later and holds 1 to {SessionEventsBody.MostEvents} events.");
        }

        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForSession(read.SessionId), new StreamVersion(read.AfterStreamSeq), read.Max, cancellationToken).ConfigureAwait(false);
        return new SessionEventsBody([.. events.Select(Subscription.ToBody)], events.Count == read.Max);
    }

    /// <summary><c>journal.read</c>, or a session's own events (<c>session.events</c>).</summary>
    private async Task<JsonElement> ReadJournalAsync(string method, Envelope request, CancellationToken cancellationToken) => string.Equals(method, SessionMethods.Events, StringComparison.Ordinal)
        ? IpcBody.Encode(await ReadSessionEventsAsync(_reader, IpcBody.Decode<SessionEventsReadBody>(request.Body), cancellationToken).ConfigureAwait(false))
        : await ReadJournalAsync(IpcBody.Decode<JournalReadBody>(request.Body), cancellationToken).ConfigureAwait(false);

    /// <summary>The refusal of an owner-only method from another connection: what is the owner's, and where to do it (row D-P8-115 for goals).</summary>
    private static Ag1Exception NotOwner(ClientConnection from, string method)
    {
        string because = from.RoleReason is { } reason ? $"{from.Role}, because {reason}" : from.Role;
        return new Ag1Exception(ErrorCodes.RoleNotPermitted, method is UiMethods.GoalPause or UiMethods.GoalResume
            ? $"Pausing a goal, resuming it and changing its limits are the owner's. Do it from the desktop app, or from ag1s at a console whose input and output are not redirected; this connection is {because}."
            : method is UiMethods.GoalContinue
                ? $"Continuing an executing goal is the owner's. Do it from the desktop app, or from ag1s at a console whose input and output are not redirected; this connection is {because}."
            : method is UiMethods.GoalSay
                ? $"A message to a goal is the owner's: the model reads it as the owner's words. Give it from ag1s at a console whose input and output are not redirected; this connection is {because}."
            : $"'{method}' is accepted only from an owner connection; this one is {because}.");
    }

    /// <summary>The run state of a session with an open turn or not, and its active goal's phase, if any.</summary>
    internal static string RunState(bool turnOpen, GoalPhase? goal, bool paused = false, bool atLimit = false) => turnOpen
        ? SessionRunStates.Running
        : goal switch
        {
            GoalPhase.Stalled when atLimit => SessionRunStates.PausedAtLimit,
            GoalPhase.Stalled when paused => SessionRunStates.Paused,
            GoalPhase.Stalled => SessionRunStates.Stalled,
            GoalPhase.ReviewRequired => SessionRunStates.ReviewRequired,
            _ => SessionRunStates.Idle,
        };

    /// <summary>Starts the event stream. A starting point of 0 means: only what happens from now on.</summary>
    private async Task<JsonElement> SubscribeAsync(ClientConnection from, Envelope request)
    {
        long head = _hub.Head;
        long first = IpcBody.Decode<SubscribeBody>(request.Body).FromSeq;
        await from.SubscribeAsync(request.Id, first <= 0 ? head + 1 : first).ConfigureAwait(false);
        if (from.IsOwner)
        {
            // Once the subscription is answered, an owner is shown the questions that wait for one (audit 2026-12-02, P7).
            ClientConnection.AfterResponse(() => _sessions.AdoptOrphaned(from));
        }

        return IpcBody.Encode(new SubscribedBody(head));
    }

    private JsonElement Stop()
    {
        ClientConnection.AfterResponse(_stop);
        return Done();
    }
}
