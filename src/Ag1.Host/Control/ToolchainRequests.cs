using System.Globalization;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Pipes;
using Ag1.Journal;

namespace Ag1.Host.Control;

/// <summary>
/// <c>toolchain.grant</c> and <c>toolchain.revoke</c> (audit 2026-12-02, C4): host-control actions, each shown to the owner
/// who asked as exactly what will be applied and applied only with the approval spent in the batch that records it. A grant
/// is prepared before the question (resolved, refused or not, its search path and role known) and checked again before it
/// is applied. Schema 10 has no subject of their own: each question is journaled as a workspace grant's on a stream drawn
/// for it (<see cref="ApprovalSubjects.JournalSubjectOf"/>), and its digest binds the toolchain's own subject.
/// </summary>
internal sealed class ToolchainRequests
{
    private readonly HostControl _control;
    private readonly IWorkspaceGrantStore _grants;
    private readonly JournalReader _reader;
    private readonly IIdSource _ids;

    public ToolchainRequests(HostControl control, IWorkspaceGrantStore grants, JournalReader reader, IIdSource ids)
    {
        _control = control;
        _grants = grants;
        _reader = reader;
        _ids = ids;
    }

    /// <summary>Grants <paramref name="directory"/> once the owner approves exactly what it opens to every container.</summary>
    public async Task<ToolchainGrant> GrantAsync(ClientConnection from, string directory, CancellationToken cancellationToken)
    {
        ToolchainGrantPlan plan = await _grants.PrepareToolchainGrantAsync(directory, cancellationToken).ConfigureAwait(false);
        var action = new ControlAction(
            ApprovalSubjects.ToolchainGrant,
            StreamId.ForWorkspace(plan.RequestedFor),
            ControlDigests.ToolchainGrant(plan),
            await CurrentPolicyAsync(cancellationToken).ConfigureAwait(false),
            [
                new ApprovalField("Toolchain", plan.Path),
                new ApprovalField("Kind", Kind(plan.Role)),
                new ApprovalField("Access", Access(plan.Access)),
                new ApprovalField("Search path", plan.SearchDirectories.Count == 0 ? "Nothing is added: a package cache is read where it is, never run." : string.Join("; ", plan.SearchDirectories)),
                new ApprovalField("Identity", string.Create(CultureInfo.InvariantCulture, $"volume serial {plan.VolumeSerial:x16}, file id {plan.FileId:x32}"), Detail: true),
            ]);
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            return await _grants.ApplyToolchainGrantAsync(plan, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            bool swapped = failed is Ag1Exception { Code: var code } && code == ErrorCodes.ApprovalStale;
            await _control.AbandonAsync(action.Stream, approved, swapped ? VoidReason.WorkspaceMutated : VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Revokes the toolchain grant of <paramref name="directory"/> once the owner approves.</summary>
    public async Task RevokeAsync(ClientConnection from, string directory, CancellationToken cancellationToken)
    {
        string wanted = Path.IsPathFullyQualified(directory) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) : directory;
        ToolchainGrant grant = (await _grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(candidate => string.Equals(candidate.Path, wanted, StringComparison.OrdinalIgnoreCase))
            ?? throw new ContainmentException(ErrorCodes.GrantNotFound, $"'{directory}' has no active toolchain grant.");
        WorkspaceId stream = WorkspaceId.New(_ids);
        var action = new ControlAction(
            ApprovalSubjects.ToolchainRevoke,
            StreamId.ForWorkspace(stream),
            ControlDigests.ToolchainRevoke(grant.Path, stream),
            await CurrentPolicyAsync(cancellationToken).ConfigureAwait(false),
            [
                new ApprovalField("Toolchain", grant.Path),
                new ApprovalField("Effect", "Containers no longer find programs here, and any access entry the grant added is removed. Tool hosts started with it are started again."),
            ]);
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await _grants.RevokeToolchainAsync(grant.Path, stream, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            await _control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>What a toolchain of <paramref name="role"/> is, in the owner's words.</summary>
    internal static string Kind(ToolchainRole role) => role switch
    {
        ToolchainRole.NuGetPackages => "NuGet packages folder, read in place as a fallback folder; restores write to the session's own folder",
        ToolchainRole.NpmCache => "npm cache, read in place",
        ToolchainRole.CargoRegistry => "Cargo registry, read in place",
        ToolchainRole.PipCache => "pip cache, read in place",
        ToolchainRole.GoModules => "Go module cache, read in place",
        ToolchainRole.RustupHome => "rustup's tool chains, read in place by the proxies in .cargo\\bin",
        _ => "Programs that every container may run",
    };

    private static string Access(ToolchainAccess access) => access == ToolchainAccess.AlreadyReadable
        ? "Every container of every workspace (T1, T2, T3 and the verifiers) can already read and run this directory and everything in it: its installer gave app containers read access. Nothing is changed on disk; containers can never write here."
        : "Every container of every workspace (T1, T2, T3 and the verifiers) may then read and run every file in this directory and below it. An access entry for the toolchain capability is added to it, and removed again on revoke; containers can never write here.";

    private async Task<PolicyRevision> CurrentPolicyAsync(CancellationToken cancellationToken) =>
        (await Ag1.Kernel.Sessions.PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false)).Revision;
}
