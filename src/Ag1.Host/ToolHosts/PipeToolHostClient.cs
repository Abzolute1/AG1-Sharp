using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;
using Ag1.Host.Egress;
using Ag1.Tools;

namespace Ag1.Host.ToolHosts;

/// <summary>
/// The production tool host client (design spec §5.4, P3.11 step 7): one tool host per session and tier,
/// started inside its container the first time a call needs it and kept until the session is released or the
/// process fails. A connection on which a call did not end with a result is never used again. A verifier
/// (<c>check</c>) runs in a tool host of its own, in the write tier's verifiers' container, which no command or
/// background job of the write tier can open (audit 2026-12-02, C1).
/// </summary>
internal sealed class PipeToolHostClient : IToolHostClient, IAsyncDisposable
{
    // The network tier is started like the others (design spec §7.6, revision 8): its token is the write
    // tier's, and what it sends to the network the Host sends for it. The host-control tier runs a command the sandbox stopped
    // with the user's own rights, when the policy lets it (2026-12-03): no container, the user's profile and network.
    private static readonly IReadOnlyList<ContainmentTier> Tiers = [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet, ContainmentTier.HostControl];

    private readonly IContainmentLauncher _launcher;
    private readonly IWorkspaceGrantStore _grants;
    private readonly Func<IReadOnlyList<InterpreterIdentity>> _resolveInterpreters;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly string _toolHostPath;
    private readonly string _buildId;
    private readonly IEgressHandler? _egress;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<(SessionId Session, ContainmentTier Tier, ContainerRole Role), ToolHostConnection> _connections = [];
    private readonly Dictionary<SessionId, WorkspaceId> _workspaces = [];

    // The interpreters each session's last turn was admitted with, and those each tool host was started with
    // (revision 19, S-P3-12): a tool host started with others is not used again.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SessionId, IReadOnlyList<InterpreterIdentity>> _admitted = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SessionId, string[]> _programs = new();
    private readonly Dictionary<(SessionId Session, ContainmentTier Tier, ContainerRole Role), IReadOnlyList<InterpreterIdentity>> _startedWith = [];

    // The toolchain grants each tool host was started with (audit 2026-12-02, C4): its search path and its environment come
    // from them, so a tool host started before a grant or a revoke is not used again.
    private readonly Dictionary<(SessionId Session, ContainmentTier Tier, ContainerRole Role), string[]> _startedToolchains = [];

    public PipeToolHostClient(
        IContainmentLauncher launcher, IWorkspaceGrantStore grants, Func<IReadOnlyList<InterpreterIdentity>> resolveInterpreters, IRandomSource random, TimeProvider time, string toolHostPath, string buildId, IEgressHandler? egress = null)
    {
        _egress = egress;
        _launcher = launcher;
        _grants = grants;
        _resolveInterpreters = resolveInterpreters;
        _random = random;
        _time = time;
        _toolHostPath = toolHostPath;
        _buildId = buildId;
    }

    /// <inheritdoc />
    public async ValueTask<ToolHostEnvironment> DescribeAsync(SessionId sessionId, WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        _ = await GrantOfAsync(workspaceId, cancellationToken).ConfigureAwait(false);

        // The interpreters are resolved and pinned at every admission (P3.4 contract 8, revision 19, S-P3-12), and with
        // them the programs verifiers run, found only inside the granted toolchains (revision 40, C2).
        IReadOnlyList<ToolchainGrant> toolchains = await _grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<InterpreterIdentity> interpreters = [.. _resolveInterpreters(), .. Programs(toolchains, sessionId)];
        _admitted[sessionId] = interpreters;

        return new ToolHostEnvironment(Tiers, interpreters);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<InterpreterIdentity>> PinProgramsAsync(SessionId sessionId, WorkspaceId workspaceId, IReadOnlyList<string> programs, CancellationToken cancellationToken)
    {
        _ = await GrantOfAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ToolchainGrant> toolchains = await _grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<InterpreterIdentity> pinned = VerifierPrograms.Resolve(toolchains, programs);

        // Pinned again at every later admission of the session (R11), and from now for its calls.
        _programs.AddOrUpdate(sessionId, [.. programs.Where(VerifierPrograms.IsProgramName)], (_, known) => [.. known.Union(programs.Where(VerifierPrograms.IsProgramName), StringComparer.Ordinal)]);
        IReadOnlyList<InterpreterIdentity> admitted = _admitted.TryGetValue(sessionId, out IReadOnlyList<InterpreterIdentity>? known) ? known : _resolveInterpreters();
        _admitted[sessionId] = [.. admitted.Where(interpreter => !pinned.Any(added => string.Equals(added.Shell, interpreter.Shell, StringComparison.Ordinal))), .. pinned];
        return pinned;
    }

    /// <summary>The built-in verifiers' programs, and those pinned for the session's <c>.ag1s/verify.json</c> verifiers.</summary>
    private IReadOnlyList<InterpreterIdentity> Programs(IReadOnlyList<ToolchainGrant> toolchains, SessionId sessionId) =>
        VerifierPrograms.Resolve(toolchains, [.. VerifierPrograms.Files, .. _programs.GetValueOrDefault(sessionId, [])]);

    /// <inheritdoc />
    public async ValueTask<ToolHostResult> ExecuteAsync(ToolHostCall call, IToolOutputSink output, CancellationToken cancellationToken)
    {
        ContainerRole role = RoleFor(call.Tool);
        ToolHostConnection connection = await ConnectAsync(call.SessionId, call.WorkspaceId, call.Tier, role, cancellationToken).ConfigureAwait(false);
        try
        {
            return await connection.ExecuteAsync(call, output, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DropAsync((call.SessionId, call.Tier, role), connection).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// The container a call runs in (audit 2026-12-02, C1): a verifier in the write tier's verifiers' container, which no
    /// command or background job of the tier can open; every other call in its tier's own.
    /// </summary>
    internal static ContainerRole RoleFor(string tool) =>
        string.Equals(tool, ToolNames.Check, StringComparison.Ordinal) ? ContainerRole.Verifier : ContainerRole.Tier;

    /// <inheritdoc />
    public async ValueTask<WorkspaceRevision> GetWorkspaceRevisionAsync(SessionId sessionId, WorkspaceId workspaceId, WorkspaceRevisionMode mode, CancellationToken cancellationToken)
    {
        ToolHostConnection connection = await ConnectAsync(sessionId, workspaceId, ContainmentTier.ReadOnly, ContainerRole.Tier, cancellationToken).ConfigureAwait(false);
        try
        {
            return await connection.GetWorkspaceRevisionAsync(mode).ConfigureAwait(false);
        }
        catch (ToolException refused) when (refused.Code != ErrorCodes.ToolHostFailed)
        {
            // The tool host answered with a refusal: it is well, and stays.
            throw;
        }
        catch
        {
            await DropAsync((sessionId, ContainmentTier.ReadOnly, ContainerRole.Tier), connection).ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceManifest> GetWorkspaceManifestAsync(SessionId sessionId, WorkspaceId workspaceId, IReadOnlyList<string> globs, CancellationToken cancellationToken)
    {
        ToolHostConnection connection = await ConnectAsync(sessionId, workspaceId, ContainmentTier.ReadOnly, ContainerRole.Tier, cancellationToken).ConfigureAwait(false);
        try
        {
            return await connection.GetWorkspaceManifestAsync(globs).ConfigureAwait(false);
        }
        catch (ToolException refused) when (refused.Code != ErrorCodes.ToolHostFailed)
        {
            throw;
        }
        catch
        {
            await DropAsync((sessionId, ContainmentTier.ReadOnly, ContainerRole.Tier), connection).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// The owner's stop of a background job (plan revision 95, C39): the live process that started it is
    /// told to end the job's process tree at once. Like <see cref="ReleaseSessionAsync"/> it is the Host's, not an operation's:
    /// it only takes something away. False when the session has no such tool host, whose jobs ended with it; none is started.
    /// </summary>
    public async Task<bool> StopJobAsync(SessionId sessionId, JobId job)
    {
        ToolHostConnection? connection;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            connection = _connections.FirstOrDefault(pair => pair.Key.Session == sessionId && pair.Key.Role == ContainerRole.Tier
                && !pair.Value.HasExited && pair.Value.OwnsJob(job)).Value;
        }
        finally
        {
            _gate.Release();
        }

        if (connection is null)
        {
            return false;
        }

        try
        {
            await connection.StopJobAsync(job).ConfigureAwait(false);
            return true;
        }
        catch (ToolException)
        {
            // The channel broke: the tool host, and its jobs with it, are ending.
            return false;
        }
    }

    /// <summary>Ends the tool hosts of a session.</summary>
    public Task ReleaseSessionAsync(SessionId sessionId) => ReleaseAsync(key => key.Session == sessionId);

    /// <summary>
    /// Ends the tool hosts of every session that works in a workspace. A workspace cannot be revoked while a
    /// process still stands in one of its session directories.
    /// </summary>
    public Task ReleaseWorkspaceAsync(WorkspaceId workspaceId) =>
        ReleaseAsync(key => _workspaces.TryGetValue(key.Session, out WorkspaceId workspace) && workspace == workspaceId);

    private async Task ReleaseAsync(Func<(SessionId Session, ContainmentTier Tier, ContainerRole Role), bool> which)
    {
        List<ToolHostConnection> released = [];
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach ((SessionId Session, ContainmentTier Tier, ContainerRole Role) key in _connections.Keys.Where(which).ToList())
            {
                released.Add(_connections[key]);
                _connections.Remove(key);
            }
        }
        finally
        {
            _gate.Release();
        }

        foreach (ToolHostConnection connection in released)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ends every tool host.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (ToolHostConnection connection in _connections.Values)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        _connections.Clear();
        _gate.Dispose();
    }

    private async Task<WorkspaceGrant> GrantOfAsync(WorkspaceId workspaceId, CancellationToken cancellationToken) =>
        await _grants.FindAsync(workspaceId, cancellationToken).ConfigureAwait(false)
        ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Workspace {workspaceId} is not granted; grant it before a session works in it.");

    private async Task<ToolHostConnection> ConnectAsync(SessionId sessionId, WorkspaceId workspaceId, ContainmentTier tier, ContainerRole role, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<InterpreterIdentity> interpreters = _admitted.TryGetValue(sessionId, out IReadOnlyList<InterpreterIdentity>? admitted) ? admitted : _resolveInterpreters();
            string[] toolchains = [.. (await _grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false)).Select(static grant => grant.Path)];
            if (_connections.Remove((sessionId, tier, role), out ToolHostConnection? existing))
            {
                if (!existing.HasExited && _startedWith.TryGetValue((sessionId, tier, role), out IReadOnlyList<InterpreterIdentity>? startedWith) && startedWith.SequenceEqual(interpreters)
                    && _startedToolchains.TryGetValue((sessionId, tier, role), out string[]? startedToolchains) && startedToolchains.SequenceEqual(toolchains, StringComparer.Ordinal))
                {
                    _connections[(sessionId, tier, role)] = existing;
                    return existing;
                }

                await existing.DisposeAsync().ConfigureAwait(false);
            }

            WorkspaceGrant grant = await GrantOfAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            ToolHostConfig config = ToolHostConfig.For(grant, tier, contained: true, interpreters);
            var request = new LaunchRequest(tier, workspaceId, sessionId, _toolHostPath, [ToolHostConfig.Option, config.ToArgument()], LaunchRequest.MaxTimeoutMs, Role: role);
            ToolHostConnection started = await ToolHostConnection.StartAsync(_launcher, request, _random, _time, _buildId, _egress, cancellationToken).ConfigureAwait(false);
            _connections[(sessionId, tier, role)] = started;
            _startedWith[(sessionId, tier, role)] = interpreters;
            _startedToolchains[(sessionId, tier, role)] = toolchains;
            _workspaces[sessionId] = workspaceId;
            return started;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DropAsync((SessionId Session, ContainmentTier Tier, ContainerRole Role) key, ToolHostConnection connection)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connections.TryGetValue(key, out ToolHostConnection? current) && ReferenceEquals(current, connection))
            {
                _connections.Remove(key);
            }
        }
        finally
        {
            _gate.Release();
        }

        await connection.DisposeAsync().ConfigureAwait(false);
    }
}
