using System.Security.AccessControl;
using Ag1.Domain.Containment;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// Sets a grant's entries on its root and lets the system propagate them to every file and folder below, by name, as
/// <see cref="DirectorySecurity"/> sets a list (audit 2026-12-02, C7). That call respects an object below whose list is
/// protected and gives every descriptor back byte for byte when the entries are removed. <c>TreeSetNamedSecurityInfoW</c>,
/// which would report each object and stop between two, was measured on 2026-12-03 to set the list of every object it
/// reaches, a protected one included, and is not used: the grant reports its stages, the propagation's start and end, and is
/// cancelled before and after the propagation, whose rollback then removes every inherited copy.
/// </summary>
internal static class TreePropagation
{
    /// <summary>The entries of a workspace grant (<see cref="DirectoryAcl.GrantWorkspace"/>).</summary>
    public static Entry[] WorkspaceEntries(string readSid, string writeSid) =>
    [
        new(readSid, DirectoryAcl.ReadAndExecute, InheritanceFlags.ContainerInherit, PropagationFlags.None),
        new(readSid, DirectoryAcl.Read, InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly),
        new(writeSid, DirectoryAcl.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None),
    ];

    /// <summary>Adds <paramref name="entries"/> to <paramref name="root"/> and propagates them, reporting the start and the end.</summary>
    /// <exception cref="OperationCanceledException">The token was cancelled before or during the propagation; the tree may be propagated.</exception>
    public static void Add(string root, IReadOnlyList<Entry> entries, long total, IProgress<GrantProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new GrantProgress(GrantProgress.Propagating, 0, total));
        DirectoryAcl.Grant(root, entries);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new GrantProgress(GrantProgress.Propagating, total, total));
    }

    /// <summary>
    /// Removes every explicit entry of <paramref name="sids"/> from <paramref name="root"/> by name, which propagates the removal
    /// to every object below.
    /// </summary>
    public static void Remove(string root, params string[] sids) => DirectoryAcl.Remove(root, sids);
}
