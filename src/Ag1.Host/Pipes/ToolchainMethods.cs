using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Host.Control;
using Ag1.Host.Toolchains;
using Ag1.Security.Windows.Grants;

namespace Ag1.Host.Pipes;

/// <summary>
/// <c>toolchain.list</c>, <c>toolchain.detect</c>, <c>toolchain.grant</c> and <c>toolchain.revoke</c> (audit 2026-12-02, C4).
/// The two that change something are asked of the owner who sends them (<see cref="ToolchainRequests"/>); the two that read
/// are open to <c>automation</c> and change nothing. Detection reads well-known places and the Host's own <c>PATH</c>, never
/// runs a program, and says of each install found whether it is granted and, if it cannot be, why.
/// </summary>
internal sealed class ToolchainMethods(ToolchainRequests requests, IWorkspaceGrantStore grants)
{
    /// <summary>Answers one of the four methods.</summary>
    public async Task<JsonElement> DispatchAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        switch (method)
        {
            case UiMethods.ToolchainGrant:
                await requests.GrantAsync(from, Directory(request), cancellationToken).ConfigureAwait(false);
                return IpcBody.Encode(await ListAsync(cancellationToken).ConfigureAwait(false));
            case UiMethods.ToolchainRevoke:
                await requests.RevokeAsync(from, Directory(request), cancellationToken).ConfigureAwait(false);
                return IpcBody.Encode(await ListAsync(cancellationToken).ConfigureAwait(false));
            case UiMethods.ToolchainDetect:
                return IpcBody.Encode(await DetectAsync(cancellationToken).ConfigureAwait(false));
            default:
                return IpcBody.Encode(await ListAsync(cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>Every active toolchain grant as contained processes see it.</summary>
    public async Task<ToolchainListBody> ListAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ToolchainGrant> active = await grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false);
        return new ToolchainListBody([.. active.Select(static grant =>
        {
            ToolchainRole role = ToolchainLayout.RoleOf(grant.Path);
            return new ToolchainBody(grant.Path, Word(role), ToolchainLayout.SearchDirectories(grant.Path, role), ToolchainLayout.EntryAdded(grant));
        })]);
    }

    /// <summary>Every standard install found, with whether it is granted and why it could not be.</summary>
    public async Task<ToolchainDetectBody> DetectAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ToolchainGrant> active = await grants.ListToolchainsAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new List<ToolchainCandidateBody>();
        foreach ((string kind, string path) in ToolchainCandidates.Find())
        {
            if (active.FirstOrDefault(grant => string.Equals(grant.Path, path, StringComparison.OrdinalIgnoreCase)) is { } granted)
            {
                candidates.Add(new ToolchainCandidateBody(kind, granted.Path, Word(ToolchainLayout.RoleOf(granted.Path)), Granted: true));
                continue;
            }

            try
            {
                ToolchainGrantPlan plan = await grants.PrepareToolchainGrantAsync(path, cancellationToken).ConfigureAwait(false);
                candidates.Add(new ToolchainCandidateBody(kind, plan.Path, Word(plan.Role), Granted: false));
            }
            catch (GrantRefusedException refused)
            {
                candidates.Add(new ToolchainCandidateBody(kind, path, Word(ToolchainLayout.RoleOf(path)), Granted: false, refused.Message));
            }
        }

        return new ToolchainDetectBody(candidates);
    }

    /// <summary>The word of <paramref name="role"/> on the wire.</summary>
    internal static string Word(ToolchainRole role) => role switch
    {
        ToolchainRole.NuGetPackages => ToolchainRoles.NuGetPackages,
        ToolchainRole.NpmCache => ToolchainRoles.NpmCache,
        ToolchainRole.CargoRegistry => ToolchainRoles.CargoRegistry,
        ToolchainRole.PipCache => ToolchainRoles.PipCache,
        ToolchainRole.GoModules => ToolchainRoles.GoModules,
        ToolchainRole.RustupHome => ToolchainRoles.RustupHome,
        _ => ToolchainRoles.Programs,
    };


    private static string Directory(Envelope request)
    {
        string path = IpcBody.Decode<ToolchainPathBody>(request.Body).Path;
        return Path.IsPathFullyQualified(path)
            ? path
            : throw new GrantRefusedException(GrantRefusal.NotADirectory, $"'{path}' is not a full path; a toolchain is named by its directory's full path.");
    }
}
