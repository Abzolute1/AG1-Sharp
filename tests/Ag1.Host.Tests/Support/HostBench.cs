using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Host.Pipes;
using Ag1.Journal;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Containment;
using Ag1.Testing.Journals;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Support;

/// <summary>
/// A real Host in this process: its own data directory, its own pipe, the native tool host and probe from the
/// test output, and real containers. Every workspace a test grants is revoked when the bench is disposed.
/// </summary>
internal sealed class HostBench : IAsyncDisposable
{
    private static int _benches;

    private readonly string _container;
    private readonly PooledContainers _containers;
    private readonly HostComposition? _composition;
    private readonly ProviderComposition? _providers;
    private readonly TimeProvider _time;
    private readonly IIdSource? _ids;
    private readonly List<TestClient> _clients = [];
    private HostRuntime? _runtime;

    private HostBench(string container, PooledContainers containers, HostOptions options, HostComposition? composition, ProviderComposition? providers, TimeProvider time, IIdSource? ids, HostRuntime runtime)
    {
        _containers = containers;
        _time = time;
        _ids = ids;
        _container = container;
        _composition = composition;
        _providers = providers;
        Options = options;
        _runtime = runtime;
    }

    public HostOptions Options { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Starts a Host as it is installed, or composed as <paramref name="composition"/> says; with <paramref name="record"/>,
    /// recording into a directory of the bench that the Host creates; with <paramref name="providers"/>, talking to the
    /// provider it composes (plan revision 68, C2); with <paramref name="ids"/>, drawing its identifiers from them, and with
    /// <paramref name="boundaryKey"/>, keeping that boundary key in its data directory (AC-6.04, plan revision 96); with
    /// <paramref name="environment"/>, serving the data directory and pipe, with the AG1-dev switches, an environment of the test's asked for.
    /// </summary>
    public static async Task<HostBench> StartAsync(IClientVerifier? verifier = null, TimeProvider? time = null, bool offline = true, HostComposition? composition = null, bool record = false, ProviderComposition? providers = null, IIdSource? ids = null, byte[]? boundaryKey = null, HostOptions? environment = null, string? bundledSkills = null)
    {
        string container = TestManifest.CreateFolder("ag1s-host-");
        string pipe = $"ag1s-test-{Environment.ProcessId}-{Interlocked.Increment(ref _benches)}";
        // Never every registered profile: other tests' are registered beside this one (plan revision 124, H3).
        // The Host's containers come from the tests' shared pool (2026-12-03): no bench starts a container that never ran before.
        var containers = PooledContainers.Shared(static stem => Ag1.Security.Windows.ContainmentMaintenance.DeleteContainers(stem));
        try
        {
            var options = (environment ?? new HostOptions(Path.Combine(container, "data"), pipe, AppContext.BaseDirectory, ProbeToolchain.Directory, offline, "test-host"))
                with
            { InstallDirectory = AppContext.BaseDirectory, ContainedDirectory = ProbeToolchain.Directory, Offline = offline, BuildId = "test-host", RecordDirectory = record ? Path.Combine(container, "records") : null, Containers = containers, TraverseFloor = container, BundledSkills = bundledSkills ?? environment?.BundledSkills };
            if (boundaryKey is not null)
            {
                // The Host takes a key it finds in its data directory, and makes one only when there is none.
                _ = Directory.CreateDirectory(options.DataDirectory);
                await File.WriteAllBytesAsync(options.BoundaryKeyPath, boundaryKey, Ct);
            }

            TimeProvider clock = time ?? TimeProvider.System;
            return new HostBench(container, containers, options, composition, providers, clock, ids, await StartRuntimeAsync(options, verifier ?? new FixedVerifier(), clock, composition, providers, ids));
        }
        catch
        {
            containers.Dispose();
            TestManifest.DeleteFolder(container);
            throw;
        }
    }

    /// <summary>A transcript whose model gives <paramref name="responses"/> in order.</summary>
    public static string Script(params IReadOnlyList<ModelEvent>[] responses) =>
        new Transcript(seed: 1, [.. responses.Select(static events => new TranscriptEntry(null, events))]).Format();

    /// <summary>Completes when a client has asked the Host to stop.</summary>
    public Task Stopped => _runtime!.Stopped;

    /// <summary>The Host's container names, leased from the tests' pool.</summary>
    public PooledContainers Containers => _containers;

    /// <summary>The Host's workspace grants.</summary>
    public IWorkspaceGrantStore Grants => _runtime!.Grants;

    /// <summary>The Host's launcher, for tests that start a contained process the way the Host does.</summary>
    public IContainmentLauncher Launcher => _runtime!.Launcher;

    /// <summary>The Host's MCP catalog reader, for tests that put a launcher of their own on its way (plan revision 111, C10).</summary>
    internal Ag1.Host.Mcp.McpCatalog Mcp => _runtime!.Mcp;

    /// <summary>The Host's skills (2026-12-10).</summary>
    internal Ag1.Host.Skills.SkillLibrary? Skills => _runtime!.SkillLibrary;

    /// <summary>The Host's blobs (audit 2026-12-02, J3).</summary>
    internal IBlobStore Blobs => _runtime!.Blobs;

    /// <summary>The Host's journal reader (plan revision 112, C11).</summary>
    internal JournalReader Reader => _runtime!.Reader;

    /// <summary>Grants a directory as the Host itself would for an owner, without a client.</summary>
    public async Task<WorkspaceGrant> GrantAsync(string directory) => await _runtime!.Grants.GrantAsync(directory, Ct);

    /// <summary>Creates an empty directory for a test to grant.</summary>
    public string NewDirectory(string name = "workspace") => Directory.CreateDirectory(Path.Combine(_container, name)).FullName;

    public async Task<TestClient> ConnectAsync(string role = IpcProtocol.OwnerRole)
    {
        TestClient client = await TestClient.ConnectAsync(Options.PipeName, role);
        _clients.Add(client);
        return client;
    }

    /// <summary>Every event of the journal, decoded, in order.</summary>
    public async Task<IReadOnlyList<EventPayload>> EventsAsync()
    {
        await using JournalReader reader = SqliteJournal.OpenReader(Options.JournalDirectory);
        var all = new List<EventPayload>();
        long next = 1;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadAsync(new Seq(next), JournalReader.MaxPageSize, Ct);
            all.AddRange(page.Select(static one => EventRegistry.Decode(one.Type, one.SchemaVersion, one.Payload.Span)));
            if (page.Count < JournalReader.MaxPageSize)
            {
                return all;
            }

            next = page[^1].Seq.Value + 1;
        }
    }

    /// <summary>The receipt an operation ended with, read from the blob store.</summary>
    public async Task<ToolReceipt> ReceiptAsync(Sha256Digest resultDigest) =>
        ToolReceiptCodec.Decode(await File.ReadAllBytesAsync(new JournalPaths(Options.JournalDirectory).BlobFile(resultDigest), Ct));

    /// <summary>Completes when a file with this name has been created in a directory; at once if it is already there.</summary>
    public static async Task FileCreatedAsync(string directory, string name)
    {
        var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(directory, name);
        watcher.Created += (_, _) => created.TrySetResult();
        watcher.EnableRaisingEvents = true;
        if (File.Exists(Path.Combine(directory, name)))
        {
            created.TrySetResult();
        }

        await created.Task.WaitAsync(Ct);
    }

    /// <summary>
    /// Stops the Host and starts another on the same data directory and pipe, as after a restart; with
    /// <paramref name="whileStopped"/>, which may change the data directory while no Host holds it (audit J1).
    /// </summary>
    public async Task RestartAsync(Action? whileStopped = null)
    {
        await StopClientsAsync();
        await _runtime!.DisposeAsync();
        whileStopped?.Invoke();
        _runtime = await StartRuntimeAsync(Options, new FixedVerifier(), _time, _composition, _providers, _ids);
    }

    /// <summary>
    /// Ends the Host as a crash would (design spec §7.4): a writer of the test's takes over the journal while the Host still
    /// holds it and runs recovery, so nothing the old Host still tries to write is accepted; then the old Host is dropped and
    /// another starts on the same data directory and pipe.
    /// </summary>
    public async Task CrashAndRestartAsync()
    {
        await using (JournalWriter takeover = await new JournalTestOptions { BypassLock = true }.OpenWriterAsync(Options.JournalDirectory, _time, _ids ?? new UuidV7IdSource(_time), Ct))
        {
            // Recovery ran as it opened; closing it leaves its epoch closed, as a Host that stopped cleanly does.
        }

        await StopClientsAsync();
        HostRuntime dead = _runtime!;
        _runtime = null;
        await dead.DisposeAsync();
        _runtime = await StartRuntimeAsync(Options, new FixedVerifier(), _time, _composition, _providers, _ids);
    }

    /// <summary>
    /// A session in <paramref name="workspace"/> whose turn waits on the owner's answer about a write (in the locked-down level, which
    /// asks) when the Host crashes; the Host that comes back finds the turn open. The write never runs. Returns the session.
    /// </summary>
    public async Task<SessionInfoBody> SessionLeftMidTurnByACrashAsync(TestClient owner, WorkspaceId workspace)
    {
        ArgumentNullException.ThrowIfNull(owner);
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, Script(
            ModelScript.Call(("c1", "write", """{"path":"left.txt","content":"x","expectedSha256":"absent"}""")),
            ModelScript.Say("Written.")));
        Task asked = owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static question => string.Equals(question.Tool, "write", StringComparison.Ordinal));
        await owner.SubscribeAsync();
        Task<TurnResultBody> sent = owner.PromptAsync(session.SessionId, "Write it.");
        await asked.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        await CrashAndRestartAsync();
        try
        {
            await sent;
        }
        catch (Exception ended) when (ended is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The window's connection ended with the Host it was sent to.
        }

        return session;
    }

    /// <summary>Why the Host's journal does not write, as <c>host.status</c> reports it (audit J1, J4).</summary>
    internal JournalStatus Journal => _runtime!.Journal;

    private static Task<HostRuntime> StartRuntimeAsync(HostOptions options, IClientVerifier verifier, TimeProvider time, HostComposition? composition, ProviderComposition? providers, IIdSource? ids) =>
        ids is null
            ? HostRuntime.StartAsync(options, verifier, time, composition, providers, Ct)
            : HostRuntime.StartAsync(options, verifier, time, composition, providers, ids, Ct);

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Ag1.Security.Windows.Secrets.WindowsVault.Forget(Ag1.Security.Windows.Secrets.WindowsVault.PrefixOf(Options.DataDirectory));
        _containers.Dispose();
        TestManifest.DeleteFolder(_container);
    }

    /// <summary>
    /// Revokes every grant and stops the Host, keeping its folder, so a test can read every file the Host wrote once
    /// nothing holds them. Disposing the bench afterwards deletes the folder.
    /// </summary>
    public async Task StopAsync()
    {
        await StopClientsAsync();
        if (_runtime is { } runtime)
        {
            _runtime = null;
            try
            {
                foreach (WorkspaceGrant grant in await runtime.Grants.ListAsync(CancellationToken.None))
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

    private async Task StopClientsAsync()
    {
        foreach (TestClient client in _clients)
        {
            await client.DisposeAsync();
        }

        _clients.Clear();
    }
}
