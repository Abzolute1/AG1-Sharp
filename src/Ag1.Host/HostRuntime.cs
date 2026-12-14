using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Events;
using Ag1.Host.GitHub;
using Ag1.Host.Logging;
using Ag1.Host.Mcp;
using Ag1.Host.Pipes;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Host.Sessions;
using Ag1.Host.ToolHosts;
using Ag1.Journal;
using Ag1.Kernel;
using Ag1.Security.Windows;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Secrets;
using Ag1.Tools.Catalog;

namespace Ag1.Host;

/// <summary>
/// The composition root (design spec §5.2, P3.11 step 7): the journal's single writer, the containment
/// launcher and grant store, the tool host pool, the session directory and the pipe server, wired together
/// and taken down again in the reverse order.
/// </summary>
internal sealed class HostRuntime : IAsyncDisposable
{
    private const int BoundaryKeyBytes = 32;

    private readonly JournalWriter _writer;
    private readonly JournalReader _reader;
    private readonly ContainmentJournal _record;
    private readonly AclWorkspaceGrantStore _grantStore;
    private readonly PipeToolHostClient _tools;
    private readonly SessionDirectory _sessions;
    private readonly PipeServer _server;
    private readonly WindowsVault _vault;
    private readonly JournalHealth _health;
    private readonly ProviderPool _providerPool;
    private readonly HostLog _log;
    private readonly ProviderDirectory _directory;
    private readonly LocalModels.LocalModelService _local;
    private readonly Preview.PreviewRequests _preview;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private HostRuntime(
        HostOptions options, HostComposition? composition, ProviderComposition? providers, ModelCatalog models, IClientVerifier verifier, TimeProvider time, IIdSource ids, JournalWriter writer, EventHub hub, byte[] boundaryKey, HostLog log)
    {
        _log = log;
        var random = new CryptoRandomSource();
        var journal = new NotifyingJournalWriter(writer, hub);
        _writer = writer;

        // Every read of the Host runs on the journal task (CO-6, P1.4 item 8, revision 11).
        _reader = writer.Reader;
        _record = new ContainmentJournal(journal, _reader, ids);
        var connected = new System.Runtime.CompilerServices.StrongBox<GitHubParts?>();
        ContainmentOptions containment = HostContainment.Of(options, connected);
        var launcher = new Sandboxes.SandboxRoom(new AppContainerLauncher(containment, _record, time), _reader, options.Containers, log, time);
        Launcher = launcher;
        _grantStore = new AclWorkspaceGrantStore(containment, _record, launcher, ids);
        Grants = _grantStore;

        // The installed Host reaches the network through the system's resolver and the TLS connector; a composed
        // one, in the egress probes, through the seams it is given (§7.6, "Test seam").
        var egress = new EgressService(composition?.Resolver ?? new SystemResolver(), composition?.Connector ?? new TlsConnector(), writer.Blobs, _reader);
        _tools = new PipeToolHostClient(launcher, Grants, Interpreters.Resolve, random, time, ToolHostPathOf(options, composition), options.BuildId, egress);
        IToolCatalog catalog = composition?.Catalog ?? ToolCatalog.CreateDefault();
        var control = new Control.HostControl(journal, _reader, ids, time, autoApproveDevHeadless: options.DevAutoApprove);

        // The vault of this install (C35): its credentials are named by the data directory, so a test's Host never
        // reaches the owner's. A provider composed for a test reads its keys from the vault it is given.
        _vault = WindowsVault.ForInstall(writer, Redactor.Shared, options.DataDirectory);

        // The web tools (2026-12-03): the user's search choices go with each search; the Brave key is added at the egress; each site
        // contacted is told to the desktop as it is contacted, for its live icons.
        var web = new Web.WebSettings(options.DataDirectory, _vault);
        egress.Vault = providers?.Vault ?? _vault;
        egress.OnSite = hub.OnWebSite;
        // One egress for the Host: its model providers and its MCP servers over HTTP (plan revision 113, C12). It reaches an address
        // that is not public only for an endpoint of the owner's provider store (audit 2026-12-02, P1).
        _providerPool = new ProviderPool(time);

        // A key the owner is setting is checked before it is stored, through the same egress, staged in memory (provider setup of
        // 2026-12-03). The servers on this PC are looked for at the catalog's ports by the installed Host, at a test's by a test's.
        var staging = new StagingVault(providers?.Vault ?? _vault);
        IReadOnlyList<LocalCandidate> candidates = CandidatesOf(composition, providers);
        ProviderEgress hostEgress = ConnectionWiring.ProviderEgressOf(options, providers, staging, time, (origin, isPrivate) => models.Owns(origin, isPrivate) || (!isPrivate && candidates.Any(candidate => string.Equals(candidate.Origin, origin, StringComparison.Ordinal))), _providerPool);
        _directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(options.DataDirectory), _vault, hostEgress, time, candidates.Count == 0 ? null : new LocalDetector(hostEgress, time, candidates), HostProvider.BuiltIn, readLists: providers is null)
        {
            Staging = staging,
        };
        models.Attach(_directory);
        KernelOptions kernel = Agents.AgentSettings.HostKernel(boundaryKey, options.DataDirectory, out Agents.AgentSettings agents, control);
        var sessionModels = new SessionModels(models, kernel, providers?.ModelEgress is { } through ? through(hostEgress) : hostEgress, time) { Agents = agents, Skills = SkillLibrary = Skills.SkillLibrary.In(options.DataDirectory, options.SkillsProfile, options.BundledSkills) };
        Mcp = new McpCatalog(launcher, _vault, control, _reader, ids, time, options.BuildId, hostEgress) { Changed = hub.OnMcpChanged };
        var sites = new Web.SiteIcons(hostEgress, options.DataDirectory, time, options.Offline, () => web.Icons);
        (Pipes.ConnectionMethods connections, GitHubParts gitHub) = ConnectionWiring.Build(options, providers?.Connect, hostEgress, _vault, providers?.Vault ?? _vault, launcher, Grants, control, _reader, ids, Mcp, hub, time, sites, () => web.Icons);
        connected.Value = gitHub;
        // The preview (P9.0, revision 167): one per session loaded while a desktop shows previews; its boards' layouts are kept here (P9.0b, revision 177); its pictures are kept as the owner's images are and refused to a model the Host knows cannot see (row D-P8-106).
        _preview = new Preview.PreviewRequests(new Preview.PreviewBroker(time), new Preview.PreviewServers(_reader, Grants, new Preview.Board.PreviewBoardMemory(options.DataDirectory), new Preview.Mockups.MockupStore(options.DataDirectory)), options.DataDirectory, composition?.Resolver ?? new SystemResolver(), ids, time) { Blobs = writer.Blobs, Blind = session => Images.ImageReads.Blind(sessionModels.Catalog, session) };
        _sessions = new SessionDirectory(journal, _reader, writer.Blobs, _tools, catalog, Grants, hub, kernel, time, ids, options.Offline, egress, control, options.RecordDirectory, sessionModels, Mcp.Live, (session, root, token) => gitHub.SessionAsync(options.Offline, () => ConnectionWiring.ModelOf(models, session), root, session.ToString(), token))
        {
            Preview = _preview.For,
            Working = new WorkingSettings(options.DataDirectory),
            HostAdded = web.Added, FullRightsFinds = (name, token) => FullRightsPrograms.FindsAsync(name, containment, _record, token),
            Usage = new Metering.UsageLedger(_reader, new Metering.UsageLimitStore(options.DataDirectory), time) { Names = new Metering.UsageNames(models) },
        };
        hub.UsageNames = new Metering.UsageNames(models);
        var machine = new Control.UninstallMachine(ContainmentMaintenance.RegisteredOf, ContainmentMaintenance.DeleteProfiles, _vault.Entries, _vault.Purge);
        var uninstall = new Control.UninstallRequest(control, _reader, Grants, RevokeAsync, machine, () => _stopped.TrySetResult(), options.Containers);
        _health = new JournalHealth(writer, _sessions.UnloadAllAsync, hub, time);
        _local = new LocalModels.LocalModelService(options.DataDirectory, providers?.Local, time, hostEgress, hub.OnDownload);
        models.AttachLocal(_local.Startable);
        _directory.OffSamplingOf = _local.OffSamplingOf;
        _directory.LongAnswersOf = _local.LongAnswersOf;
        var router = new RequestRouter(options, _sessions, Grants, journal, _reader, control, ids, hub, () => _stopped.TrySetResult(), RevokeAsync, new ConversationReader(_reader, writer.Blobs, catalog), _vault, Mcp, uninstall, () => _health.Status, log)
        {
            LogDirectory = log.Directory,
            Local = new LocalModels.LocalModelMethods(_local),
            Icons = sites,
            Web = web,
            Sandboxes = launcher.StatusAsync,
            Connections = connections,
            Preview = _preview.Bind(_sessions, _reader),
        };
        _server = new PipeServer(options, verifier, router, _sessions, hub, _reader, random, time, log);
    }

    /// <summary>The workspace grants, for the code that hosts the Host in a test.</summary>
    public IWorkspaceGrantStore Grants { get; }

    /// <summary>The Host's one launcher, for the code that hosts the Host in a test (plan revision 107, design notes C6).</summary>
    internal IContainmentLauncher Launcher { get; }

    /// <summary>Reads the registered MCP servers' catalogs (plan revision 111, design notes C10).</summary>
    internal McpCatalog Mcp { get; }

    /// <summary>The skills of the Host's sessions (2026-12-10).</summary>
    internal Skills.SkillLibrary? SkillLibrary { get; }

    /// <summary>The Host's log (audit 2026-12-02, P4).</summary>
    internal HostLog Log => _log;

    /// <summary>The journal's blobs, for the code that hosts the Host in a test.</summary>
    internal IBlobStore Blobs => _writer.Blobs;

    /// <summary>The journal's reader, for the code that hosts the Host in a test.</summary>
    internal JournalReader Reader => _reader;

    /// <summary>The way to the desktop's preview pane (plan revision 167), for the code that hosts the Host in a test.</summary>
    internal Preview.PreviewBroker Previews => _preview.Broker;

    /// <summary>Why the journal does not write, or null while it does (audit J1, J4); <c>host.status</c> reports the same.</summary>
    internal JournalStatus Journal => _health.Status;

    /// <summary>Completes when a client has asked the Host to stop.</summary>
    public Task Stopped => _stopped.Task;

    /// <summary>Opens the journal, which runs recovery, and begins to serve clients, as the installed product.</summary>
    /// <exception cref="Ag1Exception">The journal could not be opened, another Host is running, or the installation is incomplete.</exception>
    public static Task<HostRuntime> StartAsync(HostOptions options, IClientVerifier verifier, TimeProvider time, CancellationToken cancellationToken) =>
        StartAsync(options, verifier, time, composition: null, cancellationToken);

    /// <summary>
    /// Opens the journal, which runs recovery, and begins to serve clients. A Host that is not the installed
    /// product is given a <see cref="HostComposition"/>; the installed one is given none.
    /// </summary>
    /// <exception cref="Ag1Exception">The journal could not be opened, another Host is running, or the installation is incomplete.</exception>
    public static Task<HostRuntime> StartAsync(HostOptions options, IClientVerifier verifier, TimeProvider time, HostComposition? composition, CancellationToken cancellationToken) =>
        StartAsync(options, verifier, time, composition, providers: null, cancellationToken);

    /// <summary>
    /// Opens the journal, which runs recovery, and begins to serve clients, with a provider composed for a test in place
    /// of the one <c>AG1S_PROVIDER</c> names (plan revision 68, C2).
    /// </summary>
    /// <exception cref="Ag1Exception">
    /// The journal could not be opened, another Host is running, the installation is incomplete, or <c>AG1S_PROVIDER</c>
    /// names no built-in profile.
    /// </exception>
    public static Task<HostRuntime> StartAsync(HostOptions options, IClientVerifier verifier, TimeProvider time, HostComposition? composition, ProviderComposition? providers, CancellationToken cancellationToken) =>
        StartAsync(options, verifier, time, composition, providers, new UuidV7IdSource(time), cancellationToken);

    /// <summary>
    /// Starts a Host whose identifiers come from <paramref name="ids"/>, a test seam as the resolver and the connector are: the
    /// desktop's parity with the CLI (AC-6.04; plan revision 96) runs both against Hosts that draw the same identifiers. The
    /// installed Host draws them from the clock and randomness.
    /// </summary>
    internal static async Task<HostRuntime> StartAsync(HostOptions options, IClientVerifier verifier, TimeProvider time, HostComposition? composition, ProviderComposition? providers, IIdSource ids, CancellationToken cancellationToken)
    {
        // The log is opened first, so that every step of the start, and a start that fails, is in it (audit 2026-12-02, P4); its lines
        // are held until the data directory is created, as a Host that refuses before that creates nothing.
        HostLog log = HostLog.Held(HostEnvironment.LogDirectory(options.DataDirectory), Redactor.Shared, time);
        long began = time.GetTimestamp();
        log.Info("start", $"ag1s-host {options.BuildId} starting: process {Environment.ProcessId}, offline {options.Offline}, provider {options.Provider ?? "(none)"}");
        if (options.DevIgnored is { } ignored)
        {
            log.Warn("start", $"{ignored} set to 1 and ignored: this Host serves the user's own default data directory");
        }

        try
        {
            HostRuntime runtime = await StartLoggedAsync(options, verifier, time, composition, providers, ids, log, cancellationToken).ConfigureAwait(false);
            log.Info("start", $"serving the pipe after {Milliseconds(time, began)} ms");
            StartError.Clear(options.DataDirectory);
            return runtime;
        }
        catch (Exception failed)
        {
            log.Error("start", $"the Host did not start after {Milliseconds(time, began)} ms", failed);
            log.Dispose();
            throw;
        }
    }

    /// <summary>The log's line for an upgrade of the journal's schema: from which version to which, and where the copy of the old file is.</summary>
    internal static string JournalUpgradeLine(JournalUpgrade upgrade) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the journal's schema was upgraded from version {upgrade.FromVersion} to {upgrade.ToVersion}; the file as it was is copied to {upgrade.BackupPath}");

    private static string Milliseconds(TimeProvider time, long began) => time.GetElapsedTime(began).TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<HostRuntime> StartLoggedAsync(HostOptions options, IClientVerifier verifier, TimeProvider time, HostComposition? composition, ProviderComposition? providers, IIdSource ids, HostLog log, CancellationToken cancellationToken)
    {
        // A data folder too deep for Windows PowerShell in the sandbox is refused before anything is created (row D-P8-84).
        Ag1.Security.Windows.Launching.SandboxTemp.Require(options.DataDirectory);

        if (!File.Exists(ToolHostPathOf(options, composition)) || !File.Exists(options.ProbePath))
        {
            throw new Ag1Exception(ErrorCodes.ContainmentSetupFailed, $"The installation is incomplete: '{options.ContainedDirectory}' must hold {Path.GetFileName(ToolHostPathOf(options, composition))} and ag1s-probe.exe.");
        }

        // The installation owns the entry that lets containers read this directory; the Host only checks it, before
        // it creates anything (revision 19, S-P3-32).
        ContainedExecutables.Verify(options.ContainedDirectory);
        log.Info("start", "the installation is complete");

        // A Host that would fail every request of a provider it cannot name says so before it creates anything (C1): AG1S_PROVIDER
        // names a built-in profile or one of the owner's store (audit 2026-12-02, P1), which is read here and written to nothing.
        var models = new ModelCatalog(new ModelStore(options.DataDirectory), providers?.Profile, providers is null ? options.Provider : null);
        CreateRecordDirectory(options.RecordDirectory);
        Directory.CreateDirectory(options.JournalDirectory);

        // The data directory exists from here on, and with it the log (a Host that refuses before this creates nothing).
        log.Begin();
        byte[] key = await LoadBoundaryKeyAsync(options.BoundaryKeyPath, cancellationToken).ConfigureAwait(false);
        long opening = time.GetTimestamp();
        JournalWriter writer = await OpenJournalAsync(options, time, ids, cancellationToken).ConfigureAwait(false);
        log.Info("start", $"the journal opened in {Milliseconds(time, opening)} ms, epoch {writer.Epoch.Value}{(writer.Fault is { } fault ? ", read-only: " + fault.Code.Value : string.Empty)}");
        if (writer.Upgrade is { } upgrade)
        {
            // Said once, on the open that upgraded it (2026-12-11): the copy is the way back to the build before.
            log.Info("start", JournalUpgradeLine(upgrade));
        }
        var hub = new EventHub(head: 0) { Log = log };
        HostRuntime runtime;
        try
        {
            runtime = new HostRuntime(options, composition, providers, models, verifier, time, ids, writer, hub, key, log);
        }
        catch
        {
            await writer.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        try
        {
            await AdvanceToHeadAsync(runtime._reader, hub, writer.Fault is null, cancellationToken).ConfigureAwait(false);

            // A grant a crash left pending is rolled back, and the traverse entries the active grants need are put back,
            // before any client is served (audit 2026-12-02, C7 and W). A read-only journal records nothing, so it waits.
            if (writer.Fault is null)
            {
                await runtime._grantStore.ReconcileAsync(cancellationToken).ConfigureAwait(false);

                // A user who never chose an access level has the default, Standard, from now on (2026-12-03): journaled once.
                await Ag1.Kernel.Sessions.PolicyStore.EnsureDefaultModeAsync(writer, runtime._reader, ids, cancellationToken).ConfigureAwait(false);
            }

            runtime._server.Start();
            runtime._health.Start();

            // Which keys the vault holds and which servers answer on this PC, looked at once now, never on the way of the start.
            // And the owner's local-server.txt adopted and the library read, so the first answer already counts its model.
            runtime._directory.RefreshInBackground([]);
            _ = Task.Run(runtime._local.Startable, CancellationToken.None);
        }
        catch (Exception failed)
        {
            // Logged here, as stopping the runtime closes the log with it.
            log.Error("start", "the Host did not start", failed);
            await runtime.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return runtime;
    }

    /// <summary>
    /// Opens the journal's writer; a journal that fails an integrity check, or whose storage fails, while it is opened is
    /// still held and served read-only, so its history can be read and clients are told what is wrong (audit J1; the
    /// read-only state of design spec §7.4 step 2). A journal another process writes is not opened.
    /// </summary>
    private static async Task<JournalWriter> OpenJournalAsync(HostOptions options, TimeProvider time, IIdSource ids, CancellationToken cancellationToken)
    {
        JournalOptions journal = JournalOptions.ForCurrentProcess(options.BuildId);
        try
        {
            return await SqliteJournal.OpenWriterAsync(options.JournalDirectory, journal, time, ids, cancellationToken).ConfigureAwait(false);
        }
        catch (JournalException refused) when (SqliteJournal.CanOpenReadOnly(refused))
        {
            return await SqliteJournal.OpenReadOnlyAsync(options.JournalDirectory, journal, time, ids, refused, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Starts the event hub at the journal's head; a read-only journal whose head cannot be read starts it at 0.</summary>
    private static async Task AdvanceToHeadAsync(JournalReader reader, EventHub hub, bool writing, CancellationToken cancellationToken)
    {
        try
        {
            hub.Advance((await reader.GetHeadAsync(cancellationToken).ConfigureAwait(false)).Seq.Value);
        }
        catch (JournalException) when (!writing)
        {
            // Every read of this journal says why it fails; the status says why it does not write.
        }
    }

    /// <summary>
    /// Creates the directory the owner asked sessions to be recorded in, before the Host creates anything else; a Host
    /// that cannot record as asked does not start (P5.4 contract 11; plan revision 66, C3).
    /// </summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-022</c>: the directory cannot be created.</exception>
    private static void CreateRecordDirectory(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new Ag1Exception(ErrorCodes.TranscriptRecordFailed, $"The record directory '{directory}' ({HostEnvironment.RecordVariable}) cannot be created.", error);
        }
    }

    /// <summary>Revokes a workspace, after ending the tool hosts and MCP servers that still stand in its session directories.</summary>
    public async Task RevokeAsync(Domain.Ids.WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        await _tools.ReleaseWorkspaceAsync(workspaceId).ConfigureAwait(false);
        await Mcp.Live.EndWorkspaceAsync(workspaceId).ConfigureAwait(false);
        await Grants.RevokeAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops serving, ends the turns that are running and every tool host, and closes the journal.</summary>
    public async ValueTask DisposeAsync()
    {
        // Each part is stopped whatever the one before it did, so that a fault in one never keeps the journal open (audit P6).
        await StopAsync("the journal's health watch", () => _health.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the pipe server", () => _server.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the sessions", () => _sessions.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the previews' file servers", () => _preview.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the live MCP servers", () => Mcp.Live.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the tool hosts", () => _tools.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the containment record", () => _record.DisposeAsync()).ConfigureAwait(false);

        await StopAsync("the downloads", () => _local.Downloads.DisposeAsync()).ConfigureAwait(false);

        // The directory's background reads, then the pooled provider connections (audit 2026-12-02, P10), once no session can send.
        await StopAsync("the provider directory", () => _directory.DisposeAsync()).ConfigureAwait(false);
        await StopAsync("the provider connections", () => { _providerPool.Dispose(); return ValueTask.CompletedTask; }).ConfigureAwait(false);
        await StopAsync("the vault", () => { _vault.Dispose(); return ValueTask.CompletedTask; }).ConfigureAwait(false);

        // The reader is the writer's and closes with it.
        await StopAsync("the journal", () => _writer.DisposeAsync()).ConfigureAwait(false);
        _log.Info("stop", "the Host stopped and closed its journal");
        _log.Dispose();
    }

    /// <summary>Stops one part; a failure is logged and the next part is stopped all the same.</summary>
    private async Task StopAsync(string part, Func<ValueTask> stop)
    {
        try
        {
            await stop().ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            _log.Error("stop", $"{part} failed to stop", failed);
        }
    }

    private static string ToolHostPathOf(HostOptions options, HostComposition? composition) => composition?.ToolHostPath ?? options.ToolHostPath;

    /// <summary>
    /// Where the Host looks for model servers on this PC: the installed Host at every kind's default ports of the catalog; a test's
    /// Host only where its composition says, so that no test reaches a server the owner runs.
    /// </summary>
    private static IReadOnlyList<LocalCandidate> CandidatesOf(HostComposition? composition, ProviderComposition? providers)
    {
        if (composition is null && providers is null)
        {
            return LocalDetector.Defaults(ShippedCatalog.Shipped.Local);
        }

        return [.. (providers?.Detect ?? []).Select(static pair => (Server: ShippedCatalog.Shipped.Local.Servers.FirstOrDefault(server => string.Equals(server.Kind, pair.Key, StringComparison.Ordinal)), Origin: new Uri(pair.Value)))
            .Where(static found => found.Server is not null)
            .Select(static found => new LocalCandidate(found.Server!, found.Origin.GetLeftPart(UriPartial.Authority), found.Origin.Port))];
    }

    /// <summary>
    /// The key the envelope boundaries are derived from (§7.9): 32 random bytes, created once and kept in the
    /// data directory, so that a session's boundary is the same after a restart.
    /// </summary>
    private static async Task<byte[]> LoadBoundaryKeyAsync(string path, CancellationToken cancellationToken)
    {
        if (File.Exists(path) && await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false) is { Length: BoundaryKeyBytes } stored)
        {
            return stored;
        }

        byte[] key = RandomNumberGenerator.GetBytes(BoundaryKeyBytes);
        await File.WriteAllBytesAsync(path, key, cancellationToken).ConfigureAwait(false);
        return key;
    }
}
