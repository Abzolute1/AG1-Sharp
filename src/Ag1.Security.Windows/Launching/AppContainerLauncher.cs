using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Network;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// Starts a process inside a containment tier by the eight steps of design spec §7.8, failing closed at each.
/// The process is created suspended; its job limits and its token are read back from the operating system and
/// compared with what was asked for; the launch is journaled; only then does the process run.
/// </summary>
public sealed class AppContainerLauncher : IContainmentLauncher
{
    private readonly ContainmentOptions _options;
    private readonly IContainmentJournal _journal;
    private readonly TimeProvider _time;
    private readonly IProcessNative _native;
    private readonly INetworkClassifier _networks;

    /// <summary>Creates the launcher.</summary>
    /// <param name="options">Where scratch directories live and where executables are looked up.</param>
    /// <param name="journal">Records launches and exits, and knows the active grants.</param>
    /// <param name="time">The clock the wall-clock limit runs on.</param>
    public AppContainerLauncher(ContainmentOptions options, IContainmentJournal journal, TimeProvider time)
        : this(options, journal, time, new Win32ProcessNative(), new Win32NetworkClassifier())
    {
    }

    internal AppContainerLauncher(ContainmentOptions options, IContainmentJournal journal, TimeProvider time, IProcessNative native)
        : this(options, journal, time, native, new Win32NetworkClassifier())
    {
    }

    internal AppContainerLauncher(ContainmentOptions options, IContainmentJournal journal, TimeProvider time, IProcessNative native, INetworkClassifier networks)
    {
        _options = options;
        _journal = journal;
        _time = time;
        _native = native;
        _networks = networks;
    }

    /// <summary>
    /// The clock the waits between attempts run on when Windows is out of resources. It is the real one, apart from the clock of
    /// the wall-clock limit: a launcher whose limit runs on a clock that only a test moves still retries and fails in seconds.
    /// </summary>
    internal TimeProvider RetryClock { get; init; } = TimeProvider.System;

    /// <inheritdoc />
    public async ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        JobLimits requested = JobLimits.For(Validate(request, _options.CeilingFor(request.Tier)));
        string? networks = NetworkClassesFor(request.Tier);
        WorkspaceGrant grant = await RequireGrantAsync(request.WorkspaceId, cancellationToken).ConfigureAwait(false);
        if (_options.DenyUserStation)
        {
            // The containers' way back onto the user's window station is closed, and read back, before anything is created (C5).
            UserStationDeny.Require();
        }

        IReadOnlyList<ToolchainGrant> toolchains = await _journal.ActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> searchDirectories = FullRightsPrograms.SearchDirectories(_options, toolchains);

        // Step 1: the executable is pinned and stays pinned until the process exists.
        using PinnedExecutable executable = PinnedExecutable.Resolve(request.Executable, searchDirectories, grant, request.Tier);
        string stem = await _options.Containers.StemOfAsync(grant, cancellationToken).ConfigureAwait(false);
        TokenPlan token = TokenPlan.For(request, grant, stem);
        RequireLoopbackIsolation(token, grant);
        StartPlan start;
        if (request.Tier == ContainmentTier.HostControl)
        {
            // The user's own rights (2026-12-03): the user's profile, search path and proxy, and nothing else of the Host's.
            start = new StartPlan(request, requested, token, executable, UserTier.Directory(_options.DataRoot, request.SessionId), UserTier.Variables(request.SessionId, searchDirectories, request.Variables, Environment.GetEnvironmentVariable, _options.FullRightsGitHubSignIn?.Invoke() == true ? null : UserTier.EmptyFolder(_options.DataRoot, request.SessionId)));
        }
        else
        {
            ScratchDirectories scratch = SessionScratch.Ensure(_options.DataRoot, request.WorkspaceId, request.SessionId, request.Tier, request.Role, token.ProfileName!);
            start = new StartPlan(request, requested, token, executable, scratch.Root, ChildEnvironmentBlock.Variables(request.Tier, request.SessionId, scratch, searchDirectories, request.Variables, ToolchainVariables.For(scratch, toolchains, grant.RootPath, _options.GitIdentity?.Invoke())));
        }

        PreparedLaunch? prepared = await CreateAndVerifyAsync(start, cancellationToken).ConfigureAwait(false);
        try
        {
            // Step 7: the launch is durable before the process runs. For the network tier the record says how the networks were classed.
            prepared.Receipt = prepared.Receipt! with { NetworkClasses = networks };
            EventId launched = await _journal.LaunchedAsync(request, prepared.Receipt!, cancellationToken).ConfigureAwait(false);
            _native.Resume(prepared.Process!);
            var contained = new ContainedProcess(_native, _journal, _time, request, launched, prepared);
            prepared = null;
            return contained;
        }
        finally
        {
            // Still owned here means the launch did not complete: fail closed.
            prepared?.Dispose();
        }
    }

    /// <summary>
    /// How Windows classes the connected networks, for the record of a launch in the network tier
    /// (design spec SI-05, revision 7). The classification decides nothing: the tier's token holds no
    /// internet capability, so the tier is admitted on every network. Until revision 7 its token held that
    /// capability, which reaches the local network on a public network, and the tier was refused there
    /// (blocker B-P2-02).
    /// </summary>
    /// <returns>The classification by name, such as <c>public</c>; null for a tier whose launches do not record it.</returns>
    private string? NetworkClassesFor(ContainmentTier tier) =>
        tier == ContainmentTier.WriteNet ? _networks.Classify().Label : null;

    /// <summary>
    /// Revision 32 (row S-P2-05): a container that Windows exempts from loopback isolation reaches this machine's own
    /// network services, which no tier may (N2). The exemptions are a fact of the machine that can change between two
    /// launches, and a developer tool can exempt every container at once, so they are read at every launch of an
    /// AppContainer tier, before anything is created. A list that cannot be read refuses the launch as well.
    /// </summary>
    private void RequireLoopbackIsolation(TokenPlan token, WorkspaceGrant grant)
    {
        if (token.ContainerSid is not { } container)
        {
            return;
        }

        IReadOnlyCollection<string> exempt = _networks.LoopbackExemptContainers()
            ?? throw new ContainmentException(ErrorCodes.ContainmentVerificationFailed, "Windows did not say which containers it exempts from loopback isolation, so nothing was started.");
        if (exempt.Any(sid => string.Equals(sid, container, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ContainmentException(
                ErrorCodes.ContainmentVerificationFailed,
                $"Windows exempts the container of workspace {grant.WorkspaceId} ('{token.ProfileName}') from loopback isolation, so a command could reach this machine's own network services; nothing was started. "
                + $"An administrator removes the exemption with: CheckNetIsolation LoopbackExempt -d -n={token.ProfileName}");
        }
    }

    /// <summary>
    /// Refuses what no launch may ask for and returns the limits of the launch's job: what it asked for, never more than
    /// <paramref name="ceiling"/>. The host-control tier T4 was refused until it had a reviewed caller (audit 2026-12-02, C11); it
    /// has one now (2026-12-03): the tool host of a session whose command the policy let run with the user's full rights, in
    /// Standard after the user's yes, in Full access at once. Its process is still pinned, in a job with limits read back, and
    /// journaled; it has no container and no verifier.
    /// </summary>
    private static ResourceCaps Validate(LaunchRequest request, ResourceCaps ceiling)
    {
        if (request.Tier is not (ContainmentTier.ReadOnly or ContainmentTier.Write or ContainmentTier.WriteNet or ContainmentTier.HostControl))
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, "A launch must name tier T1, T2, T3 or T4.");
        }

        if (request.Role is not (ContainerRole.Tier or ContainerRole.Verifier) || (request.Role == ContainerRole.Verifier && request.Tier != ContainmentTier.Write))
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"Tier {request.Tier} has no container for the role {request.Role}; only the write tier has a verifiers' container.");
        }

        if (request.TimeoutMs is < 1 or > LaunchRequest.MaxTimeoutMs)
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"The wall-clock limit must be 1 to {LaunchRequest.MaxTimeoutMs} ms.");
        }

        if (ChildEnvironmentBlock.Refusal(request.Variables) is { } refusal)
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, refusal);
        }

        ResourceCaps caps = request.ResourceCaps ?? ceiling;
        return caps.IsWithin(ceiling)
            ? caps
            : throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"The requested limits {caps} are not within the limits of tier {request.Tier}, {ceiling}.");
    }

    /// <summary>
    /// Steps 2 to 6, tried again after the waits of <see cref="SystemResources.RetryDelays"/> while Windows answers that it is out
    /// of resources; each failed attempt has already disposed of everything it created, so nothing ran and nothing is left.
    /// </summary>
    private async ValueTask<PreparedLaunch> CreateAndVerifyAsync(StartPlan plan, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return CreateAndVerify(plan);
            }
            catch (ContainmentException exhausted) when (SystemResources.IsExhausted(exhausted) && attempt < SystemResources.RetryDelays.Count)
            {
                await Task.Delay(SystemResources.RetryDelays[attempt], RetryClock, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Steps 2 to 6: the job with its limits read back, the suspended process with its constructed environment
    /// and its three handles, and the proof read from that process. Returns nothing unless every check passed.
    /// </summary>
    private PreparedLaunch CreateAndVerify(StartPlan plan)
    {
        PreparedLaunch? launch = new(_native);
        try
        {
            // Step 3: limits are set, read back and compared before any process is created in the job.
            _native.SetJobLimits(launch.Job, plan.Limits);
            RequireLimits(launch.Job, plan.Limits);

            // Steps 2, 4 and 5.
            launch.Process = _native.CreateSuspended(new ProcessStart(
                plan.Executable.Path,
                CommandLine.Build(plan.Executable.Path, plan.Request.Arguments),
                ChildEnvironmentBlock.Build(plan.Variables),
                plan.CurrentDirectory,
                launch.Job,
                launch.Pipes.Input.ClientSafePipeHandle,
                launch.Pipes.Output.ClientSafePipeHandle,
                launch.Pipes.Error.ClientSafePipeHandle,
                plan.Token.ContainerSid,
                plan.Token.CapabilitySids));
            launch.Pipes.ReleaseChildEnds();

            // Step 6: the token and the job are proven on the process itself, which has not run an instruction.
            TokenFacts facts = _native.QueryTokenFacts(launch.Process, launch.Job);
            plan.Token.Require(facts);
            JobLimits limits = RequireLimits(launch.Job, plan.Limits);
            launch.Receipt = new LaunchReceipt(launch.Process.Pid, limits, facts, plan.Executable.Sha256, plan.Executable.Path)
            {
                ExecutableVolumeSerial = plan.Executable.VolumeSerial,
                ExecutableFileId = plan.Executable.FileId,
                ExecutableSize = plan.Executable.Size,
            };

            PreparedLaunch verified = launch;
            launch = null;
            return verified;
        }
        finally
        {
            launch?.Dispose();
        }
    }

    /// <summary>Queries the job's limits back and requires every field to be what was asked for (AC-2.03).</summary>
    private JobLimits RequireLimits(SafeFileHandle job, JobLimits requested)
    {
        JobLimits actual = _native.QueryJobLimits(job);
        return actual == requested
            ? actual
            : throw new ContainmentException(ErrorCodes.ContainmentReadbackMismatch, $"The job limits read back as {actual}; {requested} was set.");
    }

    private async ValueTask<WorkspaceGrant> RequireGrantAsync(WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceGrant> grants = await _journal.ActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false);
        return grants.FirstOrDefault(grant => grant.WorkspaceId == workspaceId)
            ?? throw new ContainmentException(ErrorCodes.WorkspaceNotGranted, $"Workspace {workspaceId} has no active grant.");
    }


    /// <summary>Everything decided before the operating system is asked to create anything.</summary>
    private sealed record StartPlan(
        LaunchRequest Request,
        JobLimits Limits,
        TokenPlan Token,
        PinnedExecutable Executable,
        string CurrentDirectory,
        SortedDictionary<string, string> Variables);
}
