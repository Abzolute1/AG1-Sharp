using System.Globalization;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// Grants and revokes workspaces and toolchain directories through access-control entries for capability SIDs
/// (design spec P2.4 contracts 3 and 5). A workspace grant is journaled as pending with what it will change before
/// anything is changed, propagated with progress and cancellation, verified from inside a container, and only then journaled
/// as verified; anything that fails, and any grant a crash left pending, is undone completely (audit 2026-12-02, C7). The
/// folders above what is granted get a traverse entry (W), and hard-linked files a deny entry for the write tier (C3).
/// </summary>
public sealed class AclWorkspaceGrantStore : IWorkspaceGrantStore
{
    /// <summary>What the probe reports when it could read the canary and could not write beside it.</summary>
    internal const int ReadOnlyResult = 11;

    /// <summary>What the probe reports when it could read the canary and write beside it.</summary>
    internal const int ReadWriteResult = 13;

    private const int VerificationTimeoutMs = 30_000;

    private readonly ContainmentOptions _options;
    private readonly IContainmentJournal _journal;
    private readonly IContainmentLauncher _launcher;
    private readonly IIdSource _ids;
    private readonly ToolchainGrantSteps _toolchains;

    /// <summary>Creates the store.</summary>
    /// <param name="options">The data root and the probe executable.</param>
    /// <param name="journal">Records grants and revokes, and knows the active ones.</param>
    /// <param name="launcher">Runs the probe that verifies a new grant.</param>
    /// <param name="ids">The source of workspace and session ids.</param>
    public AclWorkspaceGrantStore(ContainmentOptions options, IContainmentJournal journal, IContainmentLauncher launcher, IIdSource ids)
    {
        _options = options;
        _journal = journal;
        _launcher = launcher;
        _ids = ids;
        _toolchains = new ToolchainGrantSteps(options, journal, NeededFoldersAsync);
    }

    /// <inheritdoc />
    public async ValueTask<GrantPlan> PrepareGrantAsync(string directory, CancellationToken cancellationToken)
    {
        GrantTarget target = GrantTarget.Resolve(directory);
        await RequireGrantableAsync(target, cancellationToken).ConfigureAwait(false);
        return new GrantPlan(WorkspaceId.New(_ids), target.Path, target.VolumeSerial, target.FileId);
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        ApplyGrantAsync(plan, consumption, progress: null, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, IProgress<GrantProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);

        // The directory shown is the directory granted: resolved again, and refused when it is another one now
        // (a swap or a link put in its place has another final path, volume serial or file id).
        GrantTarget target = GrantTarget.Resolve(plan.RootPath);
        if (!string.Equals(target.Path, plan.RootPath, StringComparison.Ordinal) || target.VolumeSerial != plan.VolumeSerial || target.FileId != plan.FileId)
        {
            throw new Ag1Exception(ErrorCodes.ApprovalStale, $"'{plan.RootPath}' is no longer the directory that was shown; nothing was granted.");
        }

        progress?.Report(new GrantProgress(GrantProgress.Surveying, 0, 0));
        long total = await RequireGrantableAsync(target, cancellationToken).ConfigureAwait(false);
        string original = DirectoryAcl.ReadSddl(target.Path);
        var inheritance = new InheritanceInventory(target.Path, original);
        IReadOnlyList<UInt128> linked = HardLinks.Find(target.Path, cancellationToken, inheritance);
        if (linked.Count > HardLinks.MaxFiles)
        {
            throw new GrantRefusedException(
                GrantRefusal.TooManyHardLinks,
                $"'{target.Path}' holds more than {HardLinks.MaxFiles} files with more than one name (a package store's links, or objects shared with another clone); each would need an entry of its own. Grant a directory without them, or install the packages as copies.");
        }

        WorkspaceId id = plan.WorkspaceId;
        var grant = new WorkspaceGrant(
            id,
            target.Path,
            target.VolumeSerial,
            target.FileId,
            CapabilitySids.Derive(CapabilityNames.WorkspaceRead(id)),
            CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(id)),
            CapabilityNames.Profile(id),
            original);
        IReadOnlyList<string> folders = TraverseFolders.Needed([grant.RootPath, _options.SessionsDirectory], _options.TraverseFloor);
        string stem = await DistinctStemAsync(grant, cancellationToken).ConfigureAwait(false);

        // Pending and durable, with what it will change, before the directory is touched; the approval is spent in the same
        // batch. A crash from here on leaves a pending grant, which the Host rolls back at its next start.
        await _journal.WorkspaceGrantedAsync(grant, folders, linked.Count, consumption, cancellationToken).ConfigureAwait(false);
        try
        {
            ContainerProfiles.EnsureAll(stem);
            inheritance.Save(_options.DataRoot, grant);
            HardLinks.Protect(_options.DataRoot, grant, linked);
            TreePropagation.Add(grant.RootPath, TreePropagation.WorkspaceEntries(grant.ReadSid, grant.WriteSid), total, progress, cancellationToken);

            // After the propagation: while the system computes the root's inheritance, its parent's list is the one it was made under.
            TraverseFolders.Ensure(folders);

            progress?.Report(new GrantProgress(GrantProgress.Verifying, total, total));
            await VerifyAsync(grant, cancellationToken).ConfigureAwait(false);
            await _journal.WorkspaceVerifiedAsync(grant, cancellationToken).ConfigureAwait(false);
            progress?.Report(new GrantProgress(GrantProgress.Finished, total, total));
            return grant;
        }
        catch
        {
            await RemoveAsync(grant, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// What the Host does at its start (audit 2026-12-02, C7 and W): every grant a crash left pending is rolled back, its
    /// entries purged, its check files deleted by name and its scratch directories deleted, and every folder an active grant
    /// needs gets its traverse entry back. Returns the workspaces rolled back.
    /// </summary>
    public async ValueTask<IReadOnlyList<WorkspaceId>> ReconcileAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceGrant> pending = await _journal.PendingWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false);
        foreach (WorkspaceGrant grant in pending)
        {
            await RemoveAsync(grant, cancellationToken).ConfigureAwait(false);
        }

        // The copies strength checks left when the Host was killed; none of its tool hosts runs yet.
        SessionScratch.DeleteStrengthCopies(_options.DataRoot);

        try
        {
            TraverseFolders.Ensure(await NeededFoldersAsync(except: null, cancellationToken).ConfigureAwait(false));
        }
        catch (ContainmentException)
        {
            // A folder whose access cannot be changed now costs a toolchain its way through it, and nothing else: the Host
            // still starts, and the grant that needs the folder puts the entry back when it is granted again.
        }

        return [.. pending.Select(static grant => grant.WorkspaceId)];
    }

    /// <inheritdoc />
    public async ValueTask RevokeAsync(WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceGrant grant = await FindAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new ContainmentException(ErrorCodes.GrantNotFound, $"Workspace {workspaceId} has no active grant.");
        await RemoveAsync(grant, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceGrant?> FindAsync(WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceGrant> grants = await _journal.ActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false);
        return grants.FirstOrDefault(grant => grant.WorkspaceId == workspaceId);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkspaceGrant>> ListAsync(CancellationToken cancellationToken) =>
        _journal.ActiveWorkspaceGrantsAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask<ToolchainGrant> GrantToolchainAsync(WorkspaceId requestedFor, string directory, CancellationToken cancellationToken) =>
        _toolchains.GrantAsync(requestedFor, directory, cancellationToken);

    /// <inheritdoc />
    public ValueTask<ToolchainGrantPlan> PrepareToolchainGrantAsync(string directory, CancellationToken cancellationToken) =>
        _toolchains.PrepareAsync(directory, WorkspaceId.New(_ids), cancellationToken);

    /// <inheritdoc />
    public ValueTask<ToolchainGrant> ApplyToolchainGrantAsync(ToolchainGrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        _toolchains.ApplyAsync(plan, consumption, cancellationToken);

    /// <inheritdoc />
    public async ValueTask RevokeToolchainAsync(string directory, CancellationToken cancellationToken)
    {
        ToolchainGrant grant = await _toolchains.FindAsync(directory, cancellationToken).ConfigureAwait(false);
        await _toolchains.RevokeAsync(grant, grant.RequestedFor, consumption: null, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask RevokeToolchainAsync(string directory, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        await _toolchains.RevokeAsync(await _toolchains.FindAsync(directory, cancellationToken).ConfigureAwait(false), stream, consumption, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ToolchainGrant>> ListToolchainsAsync(CancellationToken cancellationToken) =>
        _journal.ActiveToolchainGrantsAsync(cancellationToken);

    /// <summary>
    /// The folders that need a traverse entry for the active grants, leaving out <paramref name="except"/> (a workspace root
    /// or a toolchain path being revoked): those above every other workspace and toolchain and, while a workspace remains
    /// granted, those above the sessions' scratch directories.
    /// </summary>
    private async ValueTask<IReadOnlyList<string>> NeededFoldersAsync(string? except, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceGrant> workspaces = await _journal.ActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ToolchainGrant> toolchains = await _journal.ActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
        string[] roots = [.. workspaces.Select(static grant => grant.RootPath).Where(root => !string.Equals(root, except, StringComparison.OrdinalIgnoreCase))];
        string[] paths = [.. roots, .. toolchains.Select(static grant => grant.Path).Where(path => !string.Equals(path, except, StringComparison.OrdinalIgnoreCase)), .. roots.Length > 0 ? [_options.SessionsDirectory] : Array.Empty<string>()];
        return TraverseFolders.Needed(paths, _options.TraverseFloor);
    }

    /// <summary>Applies the refusal list against the machine's protected places and every active grant; returns how many entries the tree holds.</summary>
    private async ValueTask<long> RequireGrantableAsync(GrantTarget target, CancellationToken cancellationToken)
    {
        GrantRefusal refusal = GrantRules.Check(target, await _toolchains.MachinePlacesAsync(cancellationToken).ConfigureAwait(false));
        long count = 0;
        if (refusal == GrantRefusal.None)
        {
            count = target.CountEntries();
            refusal = GrantRules.CheckSize(count);
        }

        if (refusal == GrantRefusal.TooLarge)
        {
            throw new GrantRefusedException(refusal, $"'{target.Path}' holds more than {GrantTarget.MaxEntries} files and directories; grant a subdirectory of it instead.");
        }

        return refusal == GrantRefusal.None ? count : throw new GrantRefusedException(refusal, $"'{target.Path}' cannot be granted: {refusal}.");
    }

    /// <summary>
    /// Removes exactly what a workspace grant added, pending or verified: its two entries (and with them every inherited copy),
    /// the deny entries of its hard-linked files, its check files, the scratch directories of its sessions, its profiles
    /// (audit 2026-12-02, C1) and the traverse entries no other grant needs. Then records the revoke.
    /// </summary>
    private async ValueTask RemoveAsync(WorkspaceGrant grant, CancellationToken cancellationToken)
    {
        // Before the removal: while the system computes the root's inheritance, its parent's list is the one it was made under.
        IReadOnlyList<string> stillNeeded = await NeededFoldersAsync(grant.RootPath, cancellationToken).ConfigureAwait(false);
        TraverseFolders.Release(TraverseFolders.Needed([grant.RootPath, _options.SessionsDirectory], _options.TraverseFloor), stillNeeded);
        if (Directory.Exists(grant.RootPath))
        {
            TreePropagation.Remove(grant.RootPath, grant.ReadSid, grant.WriteSid);
            ObjectAcl.RestoreInheritanceMark(grant.RootPath, grant.PreGrantSddl, (grant.VolumeSerial, grant.FileId));
            foreach (string check in CheckFiles(grant))
            {
                File.Delete(check);
            }
        }

        HardLinks.Release(_options.DataRoot, grant);
        InheritanceInventory.Release(_options.DataRoot, grant);
        await SessionScratch.DeleteForWorkspaceAsync(_options.DataRoot, grant.WorkspaceId, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        ContainerProfiles.DeleteAll(grant, await _options.Containers.StemOfAsync(grant, cancellationToken).ConfigureAwait(false));
        await _journal.WorkspaceRevokedAsync(grant.WorkspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The stem of the new grant's containers, refused when a grant in force has the same one (2026-12-03): two grants in force
    /// never share a container. With containers named by the folder only a deliberate hash collision could cause it, as the same
    /// folder cannot be granted twice at once; the check makes that a certainty rather than a likelihood.
    /// </summary>
    private async ValueTask<string> DistinctStemAsync(WorkspaceGrant grant, CancellationToken cancellationToken)
    {
        string stem = await _options.Containers.StemOfAsync(grant, cancellationToken).ConfigureAwait(false);
        foreach (WorkspaceGrant other in await _journal.ActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (other.WorkspaceId != grant.WorkspaceId && string.Equals(await _options.Containers.StemOfAsync(other, cancellationToken).ConfigureAwait(false), stem, StringComparison.Ordinal))
            {
                throw new GrantRefusedException(
                    GrantRefusal.OverlapsExistingGrant,
                    $"'{grant.RootPath}' would run in the same sandbox as '{other.RootPath}', which is granted already; nothing was granted.");
            }
        }

        return stem;
    }

    /// <summary>The check files a verification writes in the root, by name: the canary and the file written beside it.</summary>
    private static string[] CheckFiles(WorkspaceGrant grant)
    {
        string canary = Path.Combine(grant.RootPath, ".ag1s-grant-check-" + grant.WorkspaceId.Value.ToString("x32", CultureInfo.InvariantCulture));
        return [canary, canary + ".w"];
    }

    /// <summary>
    /// Step 6: proves the grant from inside. In the read-only tier the probe must read a canary file and fail to
    /// write beside it; in the write tier it must do both.
    /// </summary>
    private async ValueTask VerifyAsync(WorkspaceGrant grant, CancellationToken cancellationToken)
    {
        string canary = CheckFiles(grant)[0];
        await File.WriteAllTextAsync(canary, "ag1s grant check", cancellationToken).ConfigureAwait(false);
        try
        {
            SessionId session = SessionId.New(_ids);
            int readOnly = await RunProbeAsync(grant, session, ContainmentTier.ReadOnly, canary, cancellationToken).ConfigureAwait(false);
            int write = await RunProbeAsync(grant, session, ContainmentTier.Write, canary, cancellationToken).ConfigureAwait(false);
            if (readOnly != ReadOnlyResult || write != ReadWriteResult)
            {
                throw new ContainmentException(
                    ErrorCodes.GrantVerificationFailed,
                    string.Create(CultureInfo.InvariantCulture, $"The grant of '{grant.RootPath}' did not verify: the read-only tier reported {readOnly} (expected {ReadOnlyResult}), the write tier {write} (expected {ReadWriteResult})."));
            }
        }
        finally
        {
            foreach (string check in CheckFiles(grant))
            {
                File.Delete(check);
            }
        }
    }

    private async ValueTask<int> RunProbeAsync(WorkspaceGrant grant, SessionId session, ContainmentTier tier, string canary, CancellationToken cancellationToken)
    {
        var request = new LaunchRequest(tier, grant.WorkspaceId, session, _options.ProbeExecutable, ["check-grant", "--file", canary], VerificationTimeoutMs);
        IContainedProcess probe = await _launcher.LaunchAsync(request, cancellationToken).ConfigureAwait(false);
        await using (probe.ConfigureAwait(false))
        {
            probe.StandardInput.Close();
            Task drainOutput = probe.StandardOutput.CopyToAsync(Stream.Null, cancellationToken);
            Task drainError = probe.StandardError.CopyToAsync(Stream.Null, cancellationToken);
            ContainedExit exit = await probe.Completion.ConfigureAwait(false);
            await Task.WhenAll(drainOutput, drainError).ConfigureAwait(false);
            return exit.TimedOut ? -1 : exit.ExitCode;
        }
    }
}
