using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The jump list's workspaces and the argument that opens one (P6.4 contract 7; plan revision 94,
/// design notes C38). The list holds the five workspaces whose sessions were active latest, named as the
/// sidebar names them; the app reads only <c>--workspace &lt;id&gt;</c>, an id the Host formats.
/// </summary>
public static class RecentWorkspaces
{
    /// <summary>The argument that names a workspace to open.</summary>
    public const string Argument = "--workspace";

    /// <summary>How many workspaces the list holds.</summary>
    public const int Count = 5;

    /// <summary>The workspaces to list, latest first: each one's id and name.</summary>
    public static IReadOnlyList<(string WorkspaceId, string Name)> Of(IEnumerable<SessionItem> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return [.. sessions
            .Where(static session => session.WorkspaceId.Length > 0)
            .GroupBy(static session => session.WorkspaceId, StringComparer.Ordinal)
            .Select(static group => (Id: group.Key, Name: group.Select(static session => session.WorkspaceName).FirstOrDefault(static name => name.Length > 0) ?? group.Key, Latest: group.Max(static session => session.LastActivityUtc ?? DateTimeOffset.MinValue)))
            .OrderByDescending(static workspace => workspace.Latest)
            .ThenBy(static workspace => workspace.Id, StringComparer.Ordinal)
            .Take(Count)
            .Select(static workspace => (workspace.Id, workspace.Name))];
    }

    /// <summary>The workspace <paramref name="arguments"/> name with <see cref="Argument"/>, or null: nothing else is read.</summary>
    public static string? Requested(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        for (int index = 0; index + 1 < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], Argument, StringComparison.Ordinal) && WorkspaceId.TryParse(arguments[index + 1], out WorkspaceId id))
            {
                return TypedId.Format(id);
            }
        }

        return null;
    }

    /// <summary>The latest session of <paramref name="workspaceId"/> that is not closed, else its latest; null when it has none.</summary>
    public static SessionItem? LatestSessionOf(IEnumerable<SessionItem> sessions, string workspaceId)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        SessionItem[] own = [.. sessions.Where(session => string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal))];
        return own.Where(static session => !session.IsClosed).MaxBy(static session => session.LastActivityUtc ?? DateTimeOffset.MinValue)
            ?? own.MaxBy(static session => session.LastActivityUtc ?? DateTimeOffset.MinValue);
    }
}
