using System.Security.Principal;
using Ag1.Contracts.Ipc;
using Ag1.Host;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Containment;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// A real Host in the test's process, offline, on the pipe its data directory names, exactly as the desktop finds a Host
/// from <c>AG1S_DATA_DIR</c> (plan revision 70, C3 and C7). Sessions are made through an owner test client, as the CLI
/// would make them; the desktop under test only reads them.
/// </summary>
internal sealed class DesktopHost : IAsyncDisposable
{
    /// <summary>The data directories a Host of this process serves now: the app launched on one runs from a linked install (P2).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Served = new(StringComparer.OrdinalIgnoreCase);

    private static int _workspaces;
    private readonly string _container;
    private readonly List<TestClient> _clients = [];
    private readonly Dictionary<string, string> _sessionFolders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sessionWorkspaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WorkspaceInfoBody> _namedWorkspaces = new(StringComparer.Ordinal);
    private readonly Ag1.Host.Pipes.IClientVerifier _verifier;
    private readonly ProviderComposition? _providers;
    private HostRuntime? _runtime;
    private AppRuleVerifier? _owned;

    private DesktopHost(string container, HostOptions options, HostRuntime runtime, Ag1.Host.Pipes.IClientVerifier verifier, ProviderComposition? providers)
    {
        _container = container;
        Options = options;
        _runtime = runtime;
        _verifier = verifier;
        _providers = providers;
        Served[Path.GetFullPath(options.DataDirectory)] = 0;
    }

    /// <summary>Whether a Host of this test process serves <paramref name="dataDirectory"/>.</summary>
    public static bool Serves(string dataDirectory) => Served.ContainsKey(Path.GetFullPath(dataDirectory));

    /// <summary>Marks <paramref name="dataDirectory"/> as served by this process or no longer (<see cref="ScriptedHost"/>).</summary>
    public static void Mark(string dataDirectory, bool served)
    {
        if (served)
        {
            Served[Path.GetFullPath(dataDirectory)] = 0;
        }
        else
        {
            Served.TryRemove(Path.GetFullPath(dataDirectory), out _);
        }
    }

    /// <summary>The Host's options; <see cref="HostOptions.DataDirectory"/> is what the desktop is given.</summary>
    public HostOptions Options { get; }

    /// <summary>Completes when the app first attaches as the Host's preview pane (plan revision 167).</summary>
    public Task PreviewAttached => _runtime!.Previews.Attached;

    /// <summary>
    /// Starts a Host on its own data directory, whose rule for the app is the Host's own and whose test clients are given the role
    /// they ask for (<see cref="AppRuleVerifier"/>, C27).
    /// </summary>
    public static Task<DesktopHost> StartAsync(CancellationToken cancellationToken) => StartAsync(pins: null, cancellationToken);

    /// <summary>
    /// Starts a Host as <see cref="StartAsync(CancellationToken)"/> does, whose identifiers, wall clock and boundary key are
    /// <paramref name="pins"/>' when given (AC-6.04, plan revision 96), so that two runs of one scenario write the same journal.
    /// </summary>
    public static Task<DesktopHost> StartAsync(HostPins? pins, CancellationToken cancellationToken) => StartAsync(pins, providers: null, cancellationToken);

    /// <summary>Starts a Host as <see cref="StartAsync(CancellationToken)"/> does, talking to the provider <paramref name="providers"/> composes (C43).</summary>
    public static Task<DesktopHost> StartAsync(ProviderComposition providers, CancellationToken cancellationToken) => StartAsync(pins: null, providers, cancellationToken);

    private static async Task<DesktopHost> StartAsync(HostPins? pins, ProviderComposition? providers, CancellationToken cancellationToken)
    {
        var verifier = new AppRuleVerifier();
        try
        {
            DesktopHost host = await StartAsync(verifier, pins, providers, cancellationToken);
            host._owned = verifier;
            return host;
        }
        catch
        {
            verifier.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Starts a Host on its own data directory whose clients' roles <paramref name="verifier"/> decides and whose identifiers and wall
    /// clock are <paramref name="pins"/>' (v11, stage D: an approval that has already expired on the app's clock).
    /// </summary>
    public static Task<DesktopHost> StartAsync(Ag1.Host.Pipes.IClientVerifier verifier, HostPins pins, CancellationToken cancellationToken) => StartAsync(verifier, pins, providers: null, cancellationToken);

    /// <summary>Starts a Host on its own data directory, whose clients' roles <paramref name="verifier"/> decides (C27).</summary>
    public static Task<DesktopHost> StartAsync(Ag1.Host.Pipes.IClientVerifier verifier, CancellationToken cancellationToken) => StartAsync(verifier, pins: null, providers: null, cancellationToken);

    private static async Task<DesktopHost> StartAsync(Ag1.Host.Pipes.IClientVerifier verifier, HostPins? pins, ProviderComposition? providers, CancellationToken cancellationToken)
    {
        string container = TestManifest.CreateFolder("ag1s-desk-");
        string data = pins?.DataDirectory ?? Path.Combine(container, "data");
        using var identity = WindowsIdentity.GetCurrent();
        (_, string pipe) = HostEnvironment.Locate(identity.User!.Value, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), data);
        // The Host's containers come from the tests' shared pool (2026-12-03); the slots go back when the Host is disposed.
        var options = new HostOptions(data, pipe, AppContext.BaseDirectory, ProbeToolchain.Directory, Offline: true, "test-host", RecordDirectory: null)
        {
            TraverseFloor = container,
            Containers = PooledContainers.Shared(static stem => Ag1.Security.Windows.ContainmentMaintenance.DeleteContainers(stem)),
        };
        if (pins is null)
        {
            return new DesktopHost(container, options, await HostRuntime.StartAsync(options, verifier, TimeProvider.System, composition: null, providers, cancellationToken), verifier, providers);
        }

        // The Host takes the boundary key it finds in its data directory, and makes one only when there is none.
        _ = Directory.CreateDirectory(data);
        await File.WriteAllBytesAsync(options.BoundaryKeyPath, pins.BoundaryKey, cancellationToken);
        return new DesktopHost(container, options, await HostRuntime.StartAsync(options, verifier, pins.Time, composition: null, providers: null, pins.Ids, cancellationToken), verifier, providers: null);
    }

    /// <summary>Grants a new workspace and creates a session in it, through an owner client; returns the session's id.</summary>
    public Task<string> CreateSessionAsync() => CreateSessionAsync(new Ag1.Contracts.Model.Transcript(seed: 1, []).Format());

    /// <summary>A transcript whose model gives <paramref name="responses"/> in order.</summary>
    public static string Script(params IReadOnlyList<Ag1.Contracts.Model.ModelEvent>[] responses) =>
        new Ag1.Contracts.Model.Transcript(seed: 1, [.. responses.Select(static events => new Ag1.Contracts.Model.TranscriptEntry(null, events))]).Format();

    /// <summary>A response whose model thinks <paramref name="thinking"/>, then says <paramref name="text"/> and ends the turn.</summary>
    public static IReadOnlyList<Ag1.Contracts.Model.ModelEvent> ThinkingAnswer(string thinking, string text) =>
        [new Ag1.Contracts.Model.ThinkingDelta(thinking), new Ag1.Contracts.Model.TextDelta(text), new Ag1.Contracts.Model.Usage(Input: 120, Output: 30), new Ag1.Contracts.Model.Stop(Ag1.Contracts.Model.StopReason.EndTurn)];

    /// <summary>Grants a new directory named <paramref name="name"/> as a workspace, through an owner client.</summary>
    public async Task<WorkspaceInfoBody> GrantAsync(string name) =>
        await (await OwnerAsync()).GrantAsync(Directory.CreateDirectory(Path.Combine(_container, name)).FullName);

    /// <summary>Read sessions from the Host independently of the names displayed by the desktop.</summary>
    public async Task<SessionListBody> SessionsAsync() =>
        await (await OwnerAsync()).CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());

    /// <summary>Closes <paramref name="sessionId"/>, through an owner client.</summary>
    public async Task CloseSessionAsync(string sessionId) =>
        await (await OwnerAsync()).CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(Ag1.Domain.Ids.SessionId.Parse(sessionId)));

    /// <summary>Has the owner client approve whatever it is asked (C26's captures: a write and a plan).</summary>
    public async Task ApproveEverythingAsync() => (await OwnerAsync()).ApproveEverything();

    /// <summary>
    /// UI sends need a real selection even when the answer comes from a transcript.
    /// Use a synthetic key in this isolated, offline Host and the same model picker API as Settings.
    /// </summary>
    public async Task SelectTranscriptModelAsync(string? session = null)
    {
        Assert.True(Options.Offline);
        TestClient owner = await OwnerAsync();
        ProviderBody saved = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        Assert.True(saved.Connected);
        ModelListBody selected = await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet,
            new ModelSetBody("claude-sonnet-5-5", session is null ? null : Ag1.Domain.Ids.SessionId.Parse(session), session is null ? null : "high"));
        Assert.Equal("claude-sonnet-5-5", selected.InUse);
    }

    /// <summary>Full cards require every field to be read. Small cards have their own tests.</summary>
    public async Task FullApprovalsAsync()
    {
        TestClient owner = await OwnerAsync();
        SessionSettingsBody settings = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(
            AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Full));
        Assert.Equal(ApprovalCards.Full, settings.ApprovalCards);
    }

    /// <summary>Starts a goal in <paramref name="sessionId"/> through the owner client, plan-first when asked (C26).</summary>
    public async Task StartGoalAsync(string sessionId, string objective, bool planFirst)
    {
        TurnResultBody result = await (await OwnerAsync()).CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(Ag1.Domain.Ids.SessionId.Parse(sessionId), objective, Mode: planFirst ? GoalModes.PlanFirst : GoalModes.Direct));
        Assert.True(result.Outcome == Ag1.Contracts.Events.TurnOutcome.EndTurn,
            $"The scripted goal ended with {result.Outcome} after {result.Requests} requests. {result.ErrorCode} {result.ErrorMessage}");
        Assert.Null(result.ErrorCode);
    }

    /// <summary>Sets the policy's mode, through an owner client.</summary>
    public async Task SetModeAsync(string mode) => await (await OwnerAsync()).SetModeAsync(mode);

    /// <summary>Whether the Host's vault holds <paramref name="kind"/>/<paramref name="name"/>, asked through an owner client (C35).</summary>
    public async Task<Ag1.Contracts.Ipc.SecretStatusBody> SecretStatusAsync(string kind, string name) =>
        await (await OwnerAsync()).CallAsync<Ag1.Contracts.Ipc.SecretRefBody, Ag1.Contracts.Ipc.SecretStatusBody>(Ag1.Contracts.Ipc.UiMethods.SecretStatus, new Ag1.Contracts.Ipc.SecretRefBody(kind, name));

    /// <summary>Runs one turn of <paramref name="sessionId"/>, through an owner client, as the CLI would.</summary>
    public async Task PromptAsync(string sessionId, string prompt) =>
        await (await OwnerAsync()).PromptAsync(Ag1.Domain.Ids.SessionId.Parse(sessionId), prompt);

    /// <summary>Grants a new workspace and creates a session in it whose model replays <paramref name="transcript"/>; returns the session's id.</summary>
    public async Task<string> CreateSessionAsync(string? transcript)
    {
        TestClient owner = await TestClient.ConnectAsync(Options.PipeName, IpcProtocol.OwnerRole);
        _clients.Add(owner);
        string workspace = Directory.CreateDirectory(Path.Combine(_container, "workspace-" + Interlocked.Increment(ref _workspaces).ToString(System.Globalization.CultureInfo.InvariantCulture))).FullName;
        WorkspaceInfoBody granted = await owner.GrantAsync(workspace);
        SessionInfoBody session = await owner.CreateSessionAsync(granted.WorkspaceId, transcript);
        string id = Ag1.Domain.Ids.TypedId.Format(session.SessionId);
        _sessionFolders[id] = workspace;
        _sessionWorkspaces[id] = Ag1.Domain.Ids.TypedId.Format(granted.WorkspaceId);
        return id;
    }

    /// <summary>
    /// Creates a session in the workspace folder named <paramref name="name"/>, granting it the first time (v11, stage C: a sidebar of
    /// several workspaces); returns the session's id.
    /// </summary>
    public async Task<string> CreateSessionInAsync(string name, string? transcript)
    {
        TestClient owner = await OwnerAsync();
        if (!_namedWorkspaces.TryGetValue(name, out WorkspaceInfoBody? granted))
        {
            granted = await owner.GrantAsync(Directory.CreateDirectory(Path.Combine(_container, name)).FullName);
            _namedWorkspaces[name] = granted;
        }

        SessionInfoBody session = await owner.CreateSessionAsync(granted.WorkspaceId, transcript);
        string id = Ag1.Domain.Ids.TypedId.Format(session.SessionId);
        _sessionFolders[id] = granted.RootPath;
        _sessionWorkspaces[id] = Ag1.Domain.Ids.TypedId.Format(granted.WorkspaceId);
        return id;
    }

    /// <summary>
    /// Stops the Host, keeping its grants, runs <paramref name="whileStopped"/> while no Host holds the data directory, and starts
    /// another on the same directory and pipe, as after a restart (audit J1: a journal damaged while the Host was stopped).
    /// </summary>
    public async Task RestartAsync(Action? whileStopped = null)
    {
        foreach (TestClient client in _clients)
        {
            await client.DisposeAsync();
        }

        _clients.Clear();
        await _runtime!.DisposeAsync();
        _runtime = null;
        whileStopped?.Invoke();
        _runtime = await HostRuntime.StartAsync(Options, _verifier, TimeProvider.System, composition: null, _providers, CancellationToken.None);
    }

    /// <summary>How many of <paramref name="sessionId"/>'s background tasks the Host lists as exited (C39).</summary>
    public async Task<int> ExitedJobsAsync(string sessionId) =>
        (await (await OwnerAsync()).CallAsync<WorkReadBody, WorkBody>(UiMethods.WorkRead, new WorkReadBody(Ag1.Domain.Ids.SessionId.Parse(sessionId)))).Tasks
            .Count(static task => string.Equals(task.State, WorkStates.Exited, StringComparison.Ordinal));

    /// <summary>The id of the workspace <paramref name="sessionId"/> was made in, as the Host formats it (C38).</summary>
    public string WorkspaceIdOf(string sessionId) => _sessionWorkspaces[sessionId];

    /// <summary>The folder of the workspace <paramref name="sessionId"/> was made in (C28).</summary>
    public string WorkspaceOf(string sessionId) => _sessionFolders[sessionId];

    /// <summary>The owner client the Host's sessions are made through.</summary>
    public Task<TestClient> OwnerClientAsync() => OwnerAsync();

    /// <summary>
    /// Grants <paramref name="directory"/> through the Host's grant store, with no question around it, as a test's setup does (C40): a
    /// question's digest binds the folder's identity, which Windows assigns.
    /// </summary>
    public async Task<Ag1.Domain.Containment.WorkspaceGrant> GrantDirectoryAsync(string directory) =>
        await Ag1.Domain.Ports.WorkspaceGrantStoreExtensions.GrantAsync(_runtime!.Grants, directory, CancellationToken.None);

    /// <summary>Grants <paramref name="toolchain"/> to <paramref name="workspace"/>, as the owner's grant store does (C40's S1).</summary>
    public async Task GrantToolchainAsync(Ag1.Domain.Ids.WorkspaceId workspace, string toolchain) =>
        _ = await _runtime!.Grants.GrantToolchainAsync(workspace, toolchain, CancellationToken.None);

    private async Task<TestClient> OwnerAsync()
    {
        if (_clients.Count == 0)
        {
            _clients.Add(await TestClient.ConnectAsync(Options.PipeName, IpcProtocol.OwnerRole));
        }

        return _clients[0];
    }

    /// <summary>Stops the Host, revoking its grants first, and keeps its folder.</summary>
    public async Task StopAsync()
    {
        foreach (TestClient client in _clients)
        {
            await client.DisposeAsync();
        }

        _clients.Clear();
        if (_runtime is { } runtime)
        {
            _runtime = null;
            try
            {
                foreach (Ag1.Domain.Containment.WorkspaceGrant grant in await runtime.Grants.ListAsync(CancellationToken.None))
                {
                    await runtime.RevokeAsync(grant.WorkspaceId, CancellationToken.None);
                }
            }
            finally
            {
                await runtime.DisposeAsync();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Served.TryRemove(Path.GetFullPath(Options.DataDirectory), out _);
        Ag1.Security.Windows.Secrets.WindowsVault.Forget(Ag1.Security.Windows.Secrets.WindowsVault.PrefixOf(Options.DataDirectory));
        _owned?.Dispose();
        ((PooledContainers)Options.Containers).Dispose();
        // WebView2 can release its last profile file just after BrowserProcessExited.
        // Retry only transient file races in this Host's own registered test directory.
        // A persistent lock must fail the test and leave the manifest intact.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                TestManifest.DeleteFolder(_container);
                return;
            }
            catch (IOException error) when (attempt < 12 && !deadline.IsCancellationRequested
                && (error.HResult & 0xFFFF) is 2 or 3 or 32 or 33 or 145 && Directory.Exists(_container))
            {
                // A file that disappeared between listing and deletion is already gone.
                if ((error.HResult & 0xFFFF) is 32 or 33 or 145)
                {
                    await ProfileChangedAsync(deadline.Token);
                }
            }
        }
    }

    private async Task ProfileChangedAsync(CancellationToken deadline)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = new FileSystemWatcher(_container) { IncludeSubdirectories = true };
        watch.Changed += (_, _) => changed.TrySetResult();
        watch.Deleted += (_, _) => changed.TrySetResult();
        watch.Renamed += (_, _) => changed.TrySetResult();
        watch.EnableRaisingEvents = true;
        try
        {
            await changed.Task.WaitAsync(deadline);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // Closing the last handle alone may produce no file notification. Try once more.
        }
    }
}
