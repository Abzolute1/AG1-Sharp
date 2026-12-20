using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Journal;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Network;
using Ag1.Testing.Containment;
using Ag1.Testing.Journals;
using Ag1.Testing.Manifest;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// A journal, a launcher and a grant store wired together the way the Host will wire them, in a directory of
/// their own. Every workspace and toolchain directory a test grants is revoked when the fixture is disposed,
/// whether or not the test passed.
/// </summary>
internal sealed class ContainmentFixture : IAsyncDisposable
{
    private static long _fixtures;

    private readonly string _container;
    private JournalWriter? _writer;

    private ContainmentFixture(string container, TempJournal journal, JournalWriter writer, IProcessNative? native, INetworkClassifier? networks, bool userFolders, bool denyUserStation)
    {
        _container = container;
        Journal = journal;
        _writer = writer;
        Record = new ContainmentJournal(writer, writer.Reader, journal.Ids);
        // The containers come from the tests' shared pool (2026-12-03): no fixture starts a container that never ran before. A slot's
        // profiles left by a holder killed before it revoked go before the slot is used again.
        Containers = PooledContainers.Shared(static stem => ContainmentMaintenance.DeleteContainers(stem));

        // The traverse entries stay inside the fixture's own folder unless a test asks for the user's folders above it
        // (audit 2026-12-02, W): those are shared with every other test and with a running Host.
        Options = new ContainmentOptions(Path.Combine(container, "data"), ContainmentOptions.SystemSearchDirectories(), ProbeToolchain.ProbePath, Path.Combine(container, "install"))
        {
            TraverseFloor = userFolders ? null : container,
            DenyUserStation = denyUserStation,
            Containers = Containers,
        };
        Launcher = (native, networks) switch
        {
            (null, null) => new AppContainerLauncher(Options, Record, journal.Clock),
            (not null, null) => new AppContainerLauncher(Options, Record, journal.Clock, native),
            _ => new AppContainerLauncher(Options, Record, journal.Clock, native ?? new Win32ProcessNative(), networks),
        };
        Acl = new AclWorkspaceGrantStore(Options, Record, Launcher, journal.Ids);
        Store = new ManifestGrantStore(Acl, Containers);
    }

    /// <summary>The fixture's container names, leased from the tests' pool and given back when the fixture is disposed.</summary>
    public PooledContainers Containers { get; }

    public TempJournal Journal { get; }

    public ContainmentJournal Record { get; }

    public ContainmentOptions Options { get; }

    public AppContainerLauncher Launcher { get; }

    /// <summary>The grant store, which registers every profile a grant may create in the test manifest (audit 2026-12-02, C8).</summary>
    public IWorkspaceGrantStore Store { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Creates the fixture. The optional native layer lets a test fault the readback of a launch. The optional
    /// network classification stands in for what Windows says about this machine's networks; without it the
    /// launcher asks Windows, as the Host does.
    /// </summary>
    public static async Task<ContainmentFixture> CreateAsync(IProcessNative? native = null, INetworkClassifier? networks = null, bool userFolders = false, bool denyUserStation = false)
    {
        // Workspace and session ids become AppContainer profile and capability names, which the operating system
        // shares between every test of every process; each fixture therefore draws ids from its own range.
        long firstId = ((long)Environment.ProcessId << 24) + (Interlocked.Increment(ref _fixtures) << 12);
        string container = TestManifest.CreateFolder("ag1s-contain-");
        TempJournal journal = TempJournal.Create(firstId);
        return new ContainmentFixture(container, journal, await journal.OpenWriterAsync(), native, networks, userFolders, denyUserStation);
    }

    /// <summary>The fixture's own directory.</summary>
    public string Folder => _container;

    /// <summary>The grant store itself, for what the port does not offer (the Host's start).</summary>
    public AclWorkspaceGrantStore Acl { get; }

    /// <summary>Creates an empty directory inside the fixture's own directory.</summary>
    public string NewDirectory(string name) => Directory.CreateDirectory(Path.Combine(_container, name)).FullName;

    /// <summary>Creates a directory and grants it as a workspace.</summary>
    public async Task<WorkspaceGrant> GrantWorkspaceAsync(string name = "workspace") =>
        await Store.GrantAsync(NewDirectory(name), Ct);

    /// <summary>Starts a process, closes its input, collects its output and waits for it to end.</summary>
    public async Task<RunResult> RunAsync(LaunchRequest request)
    {
        IContainedProcess process = await Launcher.LaunchAsync(request, Ct);
        await using (process)
        {
            process.StandardInput.Close();
            using var output = new StreamReader(process.StandardOutput);
            using var error = new StreamReader(process.StandardError);
            Task<string> readOutput = output.ReadToEndAsync(Ct);
            Task<string> readError = error.ReadToEndAsync(Ct);
            ContainedExit exit = await process.Completion;
            return new RunResult(process.Receipt, exit, await readOutput, await readError);
        }
    }

    /// <summary>A request with a generous wall-clock limit; the fixture's clock only moves when a test moves it.</summary>
    public static LaunchRequest Request(WorkspaceGrant grant, ContainmentTier tier, SessionId session, string executable, params string[] arguments) =>
        new(tier, grant.WorkspaceId, session, executable, arguments, TimeoutMs: 60_000);

    public SessionId NewSession() => SessionId.New(Journal.Ids);

    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (WorkspaceGrant grant in await Store.ListAsync(CancellationToken.None))
            {
                await Store.RevokeAsync(grant.WorkspaceId, CancellationToken.None);
            }

            foreach (ToolchainGrant toolchain in await Store.ListToolchainsAsync(CancellationToken.None))
            {
                await Store.RevokeToolchainAsync(toolchain.Path, CancellationToken.None);
            }
        }
        finally
        {
            await Record.DisposeAsync();
            if (_writer is { } writer)
            {
                _writer = null;
                await writer.DisposeAsync();
            }

            Journal.Dispose();
            Containers.Dispose();
            await DeleteAfterExitAsync();
        }
    }

    // A process killed with its job can leave a mapped image for a short time after it exits.
    // Keep the cleanup receipt outstanding until the entire fixture has actually been removed.
    private async Task DeleteAfterExitAsync()
    {
        TimeProvider time = TimeProvider.System;
        long start = time.GetTimestamp();
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(50), time);
        while (true)
        {
            try
            {
                TestManifest.DeleteFolder(_container);
                return;
            }
            catch (Exception failure) when (time.GetElapsedTime(start) < TimeSpan.FromSeconds(4) && (failure is UnauthorizedAccessException
                || (failure is IOException io && (io.HResult & 0xFFFF) is 5 or 32 or 33)))
            {
                await tick.WaitForNextTickAsync(CancellationToken.None);
            }
        }
    }

    /// <summary>The stem of <paramref name="grant"/>'s containers.</summary>
    public async Task<string> StemOfAsync(WorkspaceGrant grant) => await Containers.StemOfAsync(grant.WorkspaceId, grant.VolumeSerial, grant.FileId, Ct);

    /// <summary>Every profile the grant of <paramref name="workspace"/> may have registered; the pool's stems do not depend on the folder.</summary>
    public async Task<IReadOnlyList<string>> OwnedProfilesAsync(WorkspaceId workspace) =>
        CapabilityNames.OwnedProfiles(workspace, await Containers.StemOfAsync(workspace, 0, 0, Ct));

    /// <summary>The profile of <paramref name="grant"/>'s container for <paramref name="tier"/> and <paramref name="role"/>.</summary>
    public async Task<string> ProfileOfAsync(WorkspaceGrant grant, ContainmentTier tier, ContainerRole role = ContainerRole.Tier) =>
        CapabilityNames.ContainerProfile(await StemOfAsync(grant), tier, role);
}
