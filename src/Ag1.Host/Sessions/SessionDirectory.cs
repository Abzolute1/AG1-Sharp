using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Domain.StateMachines;
using Ag1.Host.Events;
using Ag1.Host.Pipes;
using Ag1.Host.Providers;
using Ag1.Host.ToolHosts;
using Ag1.Kernel;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Sessions;

/// <summary>
/// The sessions the Host has loaded (design spec P3.11 step 7, session supervision). A session is loaded
/// when it is created or first named, and stays loaded until it is closed or the Host stops.
/// </summary>
internal sealed class SessionDirectory : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _map = new();
    private readonly Dictionary<SessionId, SessionEntry> _sessions = [];
    private readonly OwnerWatchers _watchers = new();
    private readonly IJournalWriter _writer;
    private readonly IJournalReader _reader;
    private readonly IBlobStore _blobs;
    private readonly PipeToolHostClient _tools;
    private readonly IToolCatalog _catalog;
    private readonly IWorkspaceGrantStore _grants;
    private readonly EventHub _hub;
    private readonly KernelOptions _kernel;
    private readonly TimeProvider _time;
    private readonly IIdSource _ids;
    private readonly bool _offline;
    private readonly IEgressGate? _egress;
    private readonly Control.HostControl? _control;
    private readonly string? _record;
    private readonly SessionModels? _models;
    private readonly Mcp.IMcpSessions? _mcp;
    private readonly Func<SessionId, string?, CancellationToken, Task<IGitHub?>>? _gitHub;

    public SessionDirectory(
        IJournalWriter writer, IJournalReader reader, IBlobStore blobs, PipeToolHostClient tools, IToolCatalog catalog, IWorkspaceGrantStore grants, EventHub hub, KernelOptions kernel, TimeProvider time, IIdSource ids, bool offline, IEgressGate? egress = null, Control.HostControl? control = null, string? record = null, SessionModels? models = null, Mcp.IMcpSessions? mcp = null, Func<SessionId, string?, CancellationToken, Task<IGitHub?>>? gitHub = null)
    {
        _mcp = mcp;
        _gitHub = gitHub;
        _models = models;
        _record = record;
        _egress = egress;
        _control = control;
        _writer = writer;
        _reader = reader;
        _blobs = blobs;
        _tools = tools;
        _catalog = catalog;
        _grants = grants;
        _hub = hub;
        _kernel = kernel;
        _time = time;
        _ids = ids;
        _offline = offline;
        Instructions = new ProjectInstructionsSource(reader, grants, () => models?.Agents?.Instructions ?? true);
    }

    /// <summary>The Host's clock.</summary>
    public TimeProvider Time => _time;

    /// <summary>How many sessions are loaded.</summary>
    public int Count => Loaded().Length;

    /// <summary>The cost meter and the owner's spend limits, which every model request is asked of (2026-12-03); null for a Host composed without them.</summary>
    public Metering.UsageLedger? Usage { get; init; }

    /// <summary>The models of the sessions (audit 2026-12-02, P1); null for a Host composed without them.</summary>
    public SessionModels? Models => _models;

    /// <summary>The blob store the sessions keep their content in, attached images among it (images of 2026-12-04).</summary>
    public IBlobStore Blobs => _blobs;

    /// <summary>The owner's working-memory settings (context pass 2B); null for a Host composed without them, whose sessions keep their model's own budget.</summary>
    public WorkingSettings? Working { get; init; }

    /// <summary>The preview of a session loaded now (P9.0, revision 167); null without a desktop that shows previews, and then it is not offered.</summary>
    public Func<SessionId, IPreview?>? Preview { get; init; }

    /// <summary>
    /// Where the sessions' project instructions come from (2026-12-10): read before each turn of a session, while the owner has not turned
    /// them off in the agents settings.
    /// </summary>
    public ProjectInstructionsSource Instructions { get; }

    /// <summary>What the Host adds to a call's arguments, by tool (2026-12-03: the user's web search choices); nothing without it.</summary>
    public Func<string, IReadOnlyList<KeyValuePair<string, string>>>? HostAdded { get; init; }

    /// <summary>Whether a run with full rights would find a program the sandbox did not (2026-12-11); without it none is offered.</summary>
    public Func<string, CancellationToken, ValueTask<bool>>? FullRightsFinds { get; init; }

    /// <summary>Creates a session for a granted workspace.</summary>
    /// <exception cref="Ag1Exception">The workspace is not granted, or a transcript was given to a Host that is not offline.</exception>
    public Task<SessionEntry> CreateAsync(WorkspaceId workspaceId, string? transcript, CancellationToken cancellationToken) =>
        CreateAsync(workspaceId, transcript, new SessionStart(), cancellationToken);

    /// <summary>Creates a session for a granted workspace with what was decided before it existed (revision 19, B-P3-07; revision 26).</summary>
    /// <exception cref="Ag1Exception">The workspace is not granted, or a transcript was given to a Host that is not offline.</exception>
    public async Task<SessionEntry> CreateAsync(WorkspaceId workspaceId, string? transcript, SessionStart start, CancellationToken cancellationToken)
    {
        if (await _grants.FindAsync(workspaceId, cancellationToken).ConfigureAwait(false) is not { } grant)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Workspace {workspaceId} is not granted.");
        }

        var presenter = new RemoteApprovalPresenter(HelloRequiredAsync, _time, _watchers.Now);

        // The session's id is drawn now, so that it is given the default model as its own before its first turn (P1), and its MCP
        // servers are its own (audit T3).
        start = start.SessionId is null ? start with { SessionId = SessionId.New(_ids) } : start;
        (IMcpServers? mcp, IGitHub? gitHub) = await ReachAsync(start.SessionId!.Value, grant.RootPath, cancellationToken).ConfigureAwait(false);
        KernelOptions? chosen = transcript is null && _models is not null ? await _models.CreatedAsync(start.SessionId!.Value, cancellationToken).ConfigureAwait(false) : null;
        (KernelPorts ports, KernelOptions options, SessionRecording? recording) = PortsFor(transcript, presenter, mcp, gitHub, chosen, _catalog.ForWorkspace(grant.RootPath), start.SessionId!.Value);
        options = Skills.SkillsConfiguration.With(options.WithInstructions(Instructions.Read(grant)?.Found), _models?.Skills?.Shelves, start.SessionId!.Value, grant.RootPath);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SessionActor actor = await SessionActor.CreateAsync(ports, options, workspaceId, start, presenter, _hub, cancellationToken).ConfigureAwait(false);
            presenter.Bind(actor.SessionId);
            recording?.Bind(actor.SessionId);
            return Keep(actor.SessionId, new SessionEntry(actor, presenter));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The loaded session, loading it from the journal first when it is not.</summary>
    /// <exception cref="JournalException">The journal has no such session.</exception>
    public async Task<SessionEntry> LoadAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId) is { } loaded)
            {
                return loaded;
            }

            var presenter = new RemoteApprovalPresenter(HelloRequiredAsync, _time, _watchers.Now);
            presenter.Bind(sessionId);
            string? root = await SessionCatalogs.RootOfAsync(_reader, _grants, sessionId, cancellationToken).ConfigureAwait(false);
            (IMcpServers? mcp, IGitHub? gitHub) = await ReachAsync(sessionId, root, cancellationToken).ConfigureAwait(false);
            KernelOptions? chosen = _models is null ? null : await _models.OptionsAsync(sessionId, cancellationToken).ConfigureAwait(false);
            IToolCatalog catalog = root is null ? _catalog : _catalog.ForWorkspace(root);
            (KernelPorts ports, KernelOptions options, SessionRecording? recording) = PortsFor(transcript: null, presenter, mcp, gitHub, chosen, catalog, sessionId);
            options = Skills.SkillsConfiguration.With(await Instructions.ApplyAsync(sessionId, options, cancellationToken).ConfigureAwait(false), _models?.Skills?.Shelves, sessionId, root);
            recording?.Bind(sessionId);
            SessionActor actor = await SessionActor.OpenAsync(ports, options, sessionId, presenter, _hub, cancellationToken).ConfigureAwait(false);
            return Keep(sessionId, new SessionEntry(actor, presenter));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Loads a session and, when a restart left it suspended, resumes it on this explicit request (§7.4).</summary>
    public async Task<SessionEntry> ResumeAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        SessionEntry entry = await LoadAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if ((await entry.Actor.DescribeAsync().ConfigureAwait(false)).State == SessionState.Suspended)
        {
            await entry.Actor.ResumeAsync(cancellationToken).ConfigureAwait(false);
        }

        return entry;
    }

    /// <summary>Closes a session, stops its actor and ends its tool hosts.</summary>
    public async Task CloseAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        SessionEntry entry = await LoadAsync(sessionId, cancellationToken).ConfigureAwait(false);
        await entry.Actor.CloseAsync().ConfigureAwait(false);
        lock (_map)
        {
            _sessions.Remove(sessionId);
        }

        await entry.Actor.DisposeAsync().ConfigureAwait(false);
        await _tools.ReleaseSessionAsync(sessionId).ConfigureAwait(false);
        await EndMcpAsync(sessionId).ConfigureAwait(false);

        // A closed session's model is no longer chosen (P1), and what its skills were served from is no longer kept.
        _models?.Forget(sessionId);
    }

    /// <summary>Whether a loaded session has a question open for an owner (plan revision 83, C28).</summary>
    public bool IsAsking(SessionId sessionId) => Loaded().Any(entry => entry.Actor.SessionId == sessionId && entry.Presenter.IsAsking);

    /// <summary>The plan or approval the session waits on, with what it is (2026-12-11); null when it is not loaded or asks nothing.</summary>
    public (string Kind, string For)? Asked(SessionId sessionId) => Loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId)?.Presenter.Waiting;

    /// <summary>Stops the child <paramref name="child"/> of the loaded session <paramref name="sessionId"/> at once (C34); false when it does not run.</summary>
    public bool StopChild(SessionId sessionId, SubagentId child) => Loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId) is { } loaded && loaded.Actor.StopChild(child);

    /// <summary>How many subagents of the session run now (parallel subagents of 2026-12-03); 0 when it is not loaded.</summary>
    public int ChildrenRunning(SessionId sessionId) => Loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId)?.Actor.ChildrenRunning ?? 0;

    /// <summary>
    /// Stops the background job <paramref name="job"/> of the loaded session <paramref name="sessionId"/> at once (plan revision 95,
    /// C39): its tool host ends the process tree, then the session records the exit. False when the session is not loaded or has
    /// no tool host that runs jobs.
    /// </summary>
    public async Task<bool> StopJobAsync(SessionId sessionId, JobId job)
    {
        if (Loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId) is not { } loaded || !await _tools.StopJobAsync(sessionId, job).ConfigureAwait(false))
        {
            return false;
        }

        loaded.Actor.RecordJobStop(job);
        return true;
    }

    /// <summary>Whether the policy in force requires Windows Hello (C36), read when a question is asked.</summary>
    private async Task<bool> HelloRequiredAsync(CancellationToken cancellationToken) =>
        (await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false)).HelloRequired;

    /// <summary>Offers an answer to every loaded session; at most one has that approval open.</summary>
    public bool TryAnswer(ClientConnection from, ApprovalAnswerBody body)
    {
        bool accepted = false;
        foreach (SessionEntry entry in Loaded())
        {
            accepted |= entry.Presenter.TryAnswer(from, body);
        }

        return accepted;
    }

    /// <summary>
    /// Lets an owner connection that has just subscribed attend every loaded session whose questions wait for an owner, the last
    /// one having left: a window that restarts is shown them again within the grace period (audit 2026-12-02, P7). It watches the
    /// Host from now on: a question a turn asks after every owner of its session left is shown to it.
    /// </summary>
    public void AdoptOrphaned(ClientConnection owner)
    {
        _watchers.Add(owner);
        foreach (SessionEntry entry in Loaded().Where(static entry => entry.Presenter.IsOrphaned))
        {
            entry.Presenter.Attach(owner);
        }
    }

    /// <summary>Removes a closed connection from every session it attended.</summary>
    public void Detach(ClientConnection connection)
    {
        _watchers.Remove(connection);
        foreach (SessionEntry entry in Loaded())
        {
            entry.Presenter.Detach(connection);
        }
    }

    /// <summary>The turns the Host runs for its clients, which outlive the connection that sent them (P7).</summary>
    public SessionTurns Turns { get; } = new();

    /// <summary>
    /// Stops the turn of <paramref name="sessionId"/> that runs now, if one does (P7): it ends as cancelled and the session stays
    /// usable. False when the session runs no turn the Host was sent.
    /// </summary>
    public bool StopTurn(SessionId sessionId)
    {
        if (!Turns.IsRunning(sessionId) || Loaded().FirstOrDefault(entry => entry.Actor.SessionId == sessionId) is not { } loaded)
        {
            return false;
        }

        loaded.Actor.CancelTurn();
        return true;
    }


    /// <summary>
    /// Tells every loaded session that <paramref name="current"/> committed (revision 19, S-P3-24): a running turn
    /// withdraws the question it shows and voids its approval. Completes with how many approvals were voided, once
    /// each voiding is journaled.
    /// </summary>
    public async Task<int> PolicyChangedAsync(PolicyDocument current)
    {
        int[] voided = await Task.WhenAll(Loaded().Select(entry => entry.Actor.PolicyChangedAsync(current))).ConfigureAwait(false);

        // A live MCP server was started under the policy before: it ends, and the next use starts it under this one (audit T3).
        if (_mcp is not null)
        {
            await _mcp.PolicyChangedAsync().ConfigureAwait(false);
        }

        return voided.Sum();
    }

    /// <summary>
    /// Lets every loaded session go, as a restart of the Host would (audit J4): each actor stops, a turn that is running
    /// is cancelled, and the session's tool hosts end. The journal's storage has failed by then, so nothing they would
    /// still record is written; the next epoch's recovery records how their work ended, and a session is loaded again
    /// from the journal when it is next used.
    /// </summary>
    public async Task UnloadAllAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SessionEntry[] loaded;
            lock (_map)
            {
                loaded = [.. _sessions.Values];
                _sessions.Clear();
            }

            foreach (SessionEntry entry in loaded)
            {
                await entry.Actor.DisposeAsync().ConfigureAwait(false);
                await _tools.ReleaseSessionAsync(entry.Actor.SessionId).ConfigureAwait(false);
                await EndMcpAsync(entry.Actor.SessionId).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Stops every actor; a turn that is running ends as cancelled.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (SessionEntry entry in Loaded())
        {
            await entry.Actor.DisposeAsync().ConfigureAwait(false);
            await EndMcpAsync(entry.Actor.SessionId).ConfigureAwait(false);
        }

        lock (_map)
        {
            _sessions.Clear();
        }

        _gate.Dispose();
    }

    private SessionEntry[] Loaded()
    {
        lock (_map)
        {
            return [.. _sessions.Values];
        }
    }

    private SessionEntry Keep(SessionId sessionId, SessionEntry entry)
    {
        lock (_map)
        {
            _sessions[sessionId] = entry;
        }

        return entry;
    }

    /// <summary>
    /// What a session may reach beyond its tool host: its MCP servers and GitHub, each null when it has none (C11, C13); GitHub with the
    /// folder the session works in, whose repositories the GitHub guard knows as the chat's own (2026-12-03).
    /// </summary>
    private async Task<(IMcpServers? Mcp, IGitHub? GitHub)> ReachAsync(SessionId sessionId, string? root, CancellationToken cancellationToken) =>
        (_mcp is null ? null : await _mcp.ForSessionAsync(sessionId, cancellationToken).ConfigureAwait(false), _gitHub is null ? null : await _gitHub(sessionId, root, cancellationToken).ConfigureAwait(false));

    /// <summary>Ends the live MCP servers of a session that closed or was let go (audit 2026-12-02 T3).</summary>
    private Task EndMcpAsync(SessionId sessionId) => _mcp is null ? Task.CompletedTask : _mcp.EndSessionAsync(sessionId);

    /// <summary>
    /// The kernel's ports and options for a session whose model is a transcript, the Host's chosen provider, or not
    /// available; its owner's decisions are asked of the owner that attends it (plan revision 45, R12). A session of the
    /// chosen provider runs with options from its profile and calibrates (plan revision 68, C3); a transcript's usage is
    /// made up, so its session keeps the Host's options. With a record directory the model is recorded, redacted by the
    /// Host's redactor, into a file of its own, which the session names once it exists (plan revision 66, C3).
    /// </summary>
    private (KernelPorts Ports, KernelOptions Options, SessionRecording? Recording) PortsFor(string? transcript, RemoteApprovalPresenter presenter, IMcpServers? mcp, IGitHub? gitHub, KernelOptions? chosen, IToolCatalog catalog, SessionId session)
    {
        IModelProvider<ModelRequest, ModelEvent> model = new UnavailableModelProvider();
        KernelOptions options = _kernel;
        ITokenCounter? tokens = null;
        ISessionConfiguration? configuration = null;
        if (transcript is null && _models is not null)
        {
            // One switch for every session: the profile each request is sent with picks the adapter, so a session's model can
            // change between two turns (audit 2026-12-02, P1).
            // Images go to the adapters with their bytes from the blob store, or as their placeholders to a model that cannot see
            // (images of 2026-12-04).
            model = new Images.ImageFeed(_models.Switch, _blobs, _models.Catalog.VisionOf);

            options = chosen ?? _kernel with { Provider = ProviderSwitch.Unchosen };
            tokens = _models.Switch;
            configuration = _models;
            if (Working is { } working)
            {
                // The owner's working memory for the session or its model, at every turn (context pass 2B).
                options = working.Apply(options, session);
                configuration = new WorkingConfiguration(_models, working);
            }
        }

        if (transcript is not null)
        {
            if (!_offline)
            {
                throw new Ag1Exception(ErrorCodes.MethodUnavailable, "A transcript can be replayed only by a Host that runs offline (AG1S_OFFLINE=1).");
            }

            model = new TranscriptModelProvider(Transcript.Parse(transcript), strict: true);
        }

        // The pictures an answer shows are kept when it is final, and a model's own image the moment it arrives (images out of
        // 2026-12-05), whatever the model; a recording below takes them as the answer's events.
        model = new Images.ShownPictures(model, new Images.PictureKeeper(_blobs), token => SessionCatalogs.GrantOfAsync(_reader, _grants, session, token));

        SessionRecording? recording = _record is null ? null : new SessionRecording(_record);
        if (recording is not null)
        {
            model = new RecordingModelProvider(model, recording.Open, Redactor.Shared);
        }

        // The project's instructions as the folder holds them, and the skills served, before each turn (2026-12-10), whatever else gives the turn its options.
        configuration = new Skills.SkillsConfiguration(new InstructionsConfiguration(configuration ?? new FixedConfiguration(options), Instructions), _models?.Skills?.Shelves);

        var ports = new KernelPorts(_writer, _reader, _blobs, _tools, model, catalog, _time, _ids, _egress, _control is null ? null : new SessionOwnerDecisions(_control, presenter), Tokens: tokens, Mcp: mcp, GitHub: gitHub, Spend: Usage)
        {
            Configuration = configuration,
            HostAdded = HostAdded,
            FullRightsFinds = FullRightsFinds,
            Preview = Preview?.Invoke(session),
            Verdicts = Ag1.Tools.Catalog.ToolCatalog.CreateVerdict(),
        };
        return (ports, options, recording);
    }
}
