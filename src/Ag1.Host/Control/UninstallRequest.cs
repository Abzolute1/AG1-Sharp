using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Pipes;
using Ag1.Journal;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Control;

/// <summary>
/// <c>host.uninstall</c> (P8.4 contract 5; plan revision 124, design notes H3): what an uninstall must
/// undo that only the Host may, shown to the owner in full first and done only with the approval spent alone in the journal:
/// every workspace grant revoked (its stored descriptor restored and its profile deleted, as <c>workspace.revoke</c> does),
/// every toolchain grant revoked, every <c>ag1s.*</c> AppContainer profile still registered deleted, and, with <c>purge</c>,
/// every credential of this install's vault. Then the Host stops.
/// </summary>
internal sealed class UninstallRequest(
    HostControl control,
    JournalReader reader,
    IWorkspaceGrantStore grants,
    Func<WorkspaceId, CancellationToken, Task> revoke,
    UninstallMachine machine,
    Action stop,
    IContainerNames containers)
{
    public async Task<HostUninstallResultBody> RunAsync(ClientConnection from, HostUninstallBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        IReadOnlyList<WorkspaceGrant> workspaces = await grants.ListAsync(cancellationToken).ConfigureAwait(false);
        string[] toolchains = [.. (await grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false)).Select(static grant => grant.Path).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        // This installation's profiles: those of each workspace its journal ever granted (plan revision 130, H9), one per
        // container, those named by the workspace's id before 2026-12-03, and the single one of before audit 2026-12-02 (C1).
        var names = new List<string>();
        foreach (WorkspaceGrant ever in (await reader.ListWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false)).Select(static row => row.ToGrant()))
        {
            names.AddRange(CapabilityNames.OwnedProfiles(ever.WorkspaceId, await containers.StemOfAsync(ever, cancellationToken).ConfigureAwait(false)));
        }

        string[] owned = [.. names.Distinct(StringComparer.Ordinal)];
        IReadOnlyList<string> profiles = machine.Profiles(owned);
        IReadOnlyList<string>? purged = body.Purge ? machine.VaultEntries() : null;
        string[] roots = [.. workspaces.Select(static grant => grant.RootPath).Order(StringComparer.OrdinalIgnoreCase)];
        PolicyDocument policy = await PolicyStore.ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        var action = new ControlAction(
            ApprovalSubjects.HostUninstall,
            StreamId.Policy,
            ControlDigests.Uninstall(roots, toolchains, profiles, purged),
            policy.Revision,
            [
                new ApprovalField("Workspaces", roots.Length == 0 ? "None is granted." : "Revoked, each folder's permissions put back: " + string.Join("; ", roots)),
                new ApprovalField("Toolchains", toolchains.Length == 0 ? "None is granted." : "Revoked, each folder's permissions put back: " + string.Join("; ", toolchains)),
                new ApprovalField("Containers", string.Create(CultureInfo.InvariantCulture, $"{profiles.Count} AppContainer profile(s) of AG1 Sharp deleted.")),
                new ApprovalField("Vault", purged is null ? "Kept." : string.Create(CultureInfo.InvariantCulture, $"Every key this install keeps is deleted ({purged.Count}): ") + string.Join("; ", purged)),
                new ApprovalField("Afterwards", "The Host stops. Uninstall then removes the program."),
            ]);
        ControlConsumption approved = await control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            // Journal first: the approval is spent in its own batch before anything is undone.
            await control.ConsumeAloneAsync(action.Stream, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }

        foreach (WorkspaceGrant workspace in workspaces)
        {
            await revoke(workspace.WorkspaceId, cancellationToken).ConfigureAwait(false);
        }

        foreach (string toolchain in toolchains)
        {
            await grants.RevokeToolchainAsync(toolchain, cancellationToken).ConfigureAwait(false);
        }

        int deleted = machine.DeleteProfiles(owned).Count;
        int credentials = body.Purge ? machine.Purge() : 0;
        ClientConnection.AfterResponse(stop);
        return new HostUninstallResultBody(workspaces.Count, toolchains.Length, deleted, credentials, body.Purge ? [] : machine.VaultEntries());
    }
}
