using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Host.Sessions;

/// <summary>The tool catalog a loaded session works with.</summary>
internal static class SessionCatalogs
{
    /// <summary>
    /// The catalog of a session's workspace (audit 2026-12-02, T8): <paramref name="catalog"/> for the root its workspace was
    /// granted at, so that a call naming a place below that root by its absolute path prepares, in the Kernel and wherever the
    /// Host describes the session's calls, as the path below it. The catalog itself when the session or its grant is not found.
    /// </summary>
    public static async Task<IToolCatalog> OfAsync(IJournalReader reader, IWorkspaceGrantStore grants, IToolCatalog catalog, SessionId sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return await RootOfAsync(reader, grants, sessionId, cancellationToken).ConfigureAwait(false) is { } root ? catalog.ForWorkspace(root) : catalog;
    }

    /// <summary>The root a session's workspace was granted at; null when the session or its grant is not found.</summary>
    public static async Task<string?> RootOfAsync(IJournalReader reader, IWorkspaceGrantStore grants, SessionId sessionId, CancellationToken cancellationToken) =>
        (await GrantOfAsync(reader, grants, sessionId, cancellationToken).ConfigureAwait(false))?.RootPath;

    /// <summary>The grant of a session's workspace; null when the session or its grant is not found.</summary>
    public static async Task<Domain.Containment.WorkspaceGrant?> GrantOfAsync(IJournalReader reader, IWorkspaceGrantStore grants, SessionId sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(grants);
        IReadOnlyList<JournalEvent> first = await reader.ReadStreamAsync(Domain.Primitives.StreamId.ForSession(sessionId), default, 1, cancellationToken).ConfigureAwait(false);
        return first is [{ } created]
            && Contracts.Events.EventRegistry.Decode(created.Type, created.SchemaVersion, created.Payload.Span) is Contracts.Events.SessionCreated { WorkspaceId: var workspaceId }
                ? await grants.FindAsync(workspaceId, cancellationToken).ConfigureAwait(false)
                : null;
    }
}
