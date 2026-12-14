using System.Collections.ObjectModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The sidebar's sessions grouped by workspace (v11; audit D13), kept equal to the Host's list by changing only what changed: a
/// session the Host no longer lists leaves its group, a new one enters its group, and a session whose turn starts or ends, or
/// which waits for an approval, has its one row updated in place. The list a view shows is made once and never replaced, so
/// that its rows' containers, the selection and the scroll position survive every refresh.
/// <para>
/// The order is stable: the newest session first in its workspace, and the workspace whose newest session is newest first.
/// The Host lists sessions in the order they were made, so a row moves only when a session is made or leaves, never because a
/// turn ran; what waits for the owner is marked by its row's glyph and word, not moved.
/// </para>
/// </summary>
public sealed class SessionGroups
{
    private readonly Dictionary<string, SessionRow> _rows = new(StringComparer.Ordinal);
    private string? _open;

    /// <summary>The groups, in the sidebar's order; the same collection for the life of the list.</summary>
    public ObservableCollection<SessionGroup> Groups { get; } = [];

    /// <summary>Every row, in the order the sidebar shows them.</summary>
    public IEnumerable<SessionRow> Rows => Groups.SelectMany(static group => group);

    /// <summary>The row of <paramref name="sessionId"/>; null when the list has none.</summary>
    public SessionRow? Find(string? sessionId) => sessionId is not null && _rows.TryGetValue(sessionId, out SessionRow? row) ? row : null;

    /// <summary>The row before (<paramref name="step"/> -1) or after (+1) the row of <paramref name="sessionId"/>, or the first row when it has none; null at an end.</summary>
    public SessionRow? Beside(string? sessionId, int step)
    {
        SessionRow[] rows = [.. Rows];
        int at = Array.FindIndex(rows, row => string.Equals(row.SessionId, sessionId, StringComparison.Ordinal));
        if (at < 0)
        {
            return rows.Length == 0 ? null : step > 0 ? rows[0] : rows[^1];
        }

        int next = at + Math.Sign(step);
        return next >= 0 && next < rows.Length ? rows[next] : null;
    }

    /// <summary>
    /// Makes the groups say what <paramref name="sessions"/>, the Host's list in its order, says as of <paramref name="now"/>: every
    /// session it lists but a chat with no message yet (<see cref="SessionItem.IsListed"/>), which leaves the list like any other.
    /// </summary>
    public void Reconcile(IReadOnlyList<SessionItem> sessions, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        SessionItem[] listed = [.. sessions.Where(static session => session.IsListed)];
        List<(string Key, string Name, List<SessionItem> Items)> wanted = Wanted(listed);
        var keep = new HashSet<string>(listed.Select(static session => session.SessionId), StringComparer.Ordinal);

        // What left the list leaves first: its rows, then a group with no rows wanted.
        foreach (SessionGroup group in Groups.ToArray())
        {
            for (int index = group.Count - 1; index >= 0; index--)
            {
                if (!keep.Contains(group[index].SessionId))
                {
                    _ = _rows.Remove(group[index].SessionId);
                    group.RemoveAt(index);
                }
            }

            if (!wanted.Exists(one => string.Equals(one.Key, group.Key, StringComparison.Ordinal)))
            {
                _ = Groups.Remove(group);
            }
        }

        for (int place = 0; place < wanted.Count; place++)
        {
            (string key, string name, List<SessionItem> items) = wanted[place];
            SessionGroup group = Place(key, name, place);
            for (int index = 0; index < items.Count; index++)
            {
                PlaceRow(group, items[index], index, now);
            }

            for (int index = group.Count - 1; index >= items.Count; index--)
            {
                // A row that moved to another workspace's group; the Host never moves a session, but the list stays true if it did.
                group.RemoveAt(index);
            }
        }
    }

    /// <summary>
    /// Makes <paramref name="sessionId"/>'s row the one that reads as open, and every other row not; with null, or a session the list
    /// does not show, none does. A row made later for that session reads as open from the start.
    /// </summary>
    public void Open(string? sessionId)
    {
        _open = sessionId;
        foreach (SessionRow row in _rows.Values)
        {
            row.IsOpen = string.Equals(row.SessionId, sessionId, StringComparison.Ordinal);
        }
    }

    /// <summary>Moves every row's clock to <paramref name="now"/>, so that the ages shown stay true.</summary>
    public void Tick(DateTimeOffset now)
    {
        foreach (SessionRow row in _rows.Values)
        {
            row.Tick(now);
        }
    }

    /// <summary>The key of the pinned sessions' group, first in the list.</summary>
    public const string PinnedKey = "pinned";

    /// <summary>The key of the archived sessions' group, last in the list.</summary>
    public const string ArchivedKey = "archived";

    /// <summary>
    /// Where a session's row belongs: Pinned (the owner's, 2026-12-03) above everything, Archived below everything, otherwise under its
    /// workspace, by its id, which never changes.
    /// </summary>
    private static string KeyOf(SessionItem session) => session.Facts.Archived ? ArchivedKey : session.Facts.Pinned ? PinnedKey : session.WorkspaceId;

    /// <summary>The groups wanted, in order, each with its sessions in order: newest first; Pinned first and Archived last.</summary>
    private static List<(string Key, string Name, List<SessionItem> Items)> Wanted(SessionItem[] sessions)
    {
        var groups = new List<(string Key, string Name, List<SessionItem> Items)>();
        for (int index = sessions.Length - 1; index >= 0; index--)
        {
            SessionItem session = sessions[index];
            string key = KeyOf(session);
            int at = groups.FindIndex(one => string.Equals(one.Key, key, StringComparison.Ordinal));
            if (at < 0)
            {
                string name = key switch
                {
                    PinnedKey => "Pinned",
                    ArchivedKey => "Archived",
                    _ => session.WorkspaceName,
                };
                groups.Add((key, name, [session]));
            }
            else
            {
                groups[at].Items.Add(session);
            }
        }

        // Pinned first, Archived last; the workspaces keep their order between them.
        return [.. groups.OrderBy(static group => group.Key switch { PinnedKey => 0, ArchivedKey => 2, _ => 1 })];
    }

    /// <summary>The group of <paramref name="key"/> at <paramref name="place"/>: kept and moved there, or made.</summary>
    private SessionGroup Place(string key, string name, int place)
    {
        int found = -1;
        for (int index = 0; index < Groups.Count; index++)
        {
            if (string.Equals(Groups[index].Key, key, StringComparison.Ordinal))
            {
                found = index;
                break;
            }
        }

        if (found < 0)
        {
            var made = new SessionGroup(key, name.Length > 0 ? name : key);
            Groups.Insert(place, made);
            return made;
        }

        if (found != place)
        {
            Groups.Move(found, place);
        }

        SessionGroup group = Groups[place];
        if (name.Length > 0)
        {
            // A workspace the Host no longer names (revoked, say) keeps the name it was shown with.
            group.Name = name;
        }

        return group;
    }

    /// <summary>The row of <paramref name="session"/> at <paramref name="place"/> in <paramref name="group"/>: kept, moved there and updated, or made.</summary>
    private void PlaceRow(SessionGroup group, SessionItem session, int place, DateTimeOffset now)
    {
        int found = -1;
        for (int index = place; index < group.Count; index++)
        {
            if (string.Equals(group[index].SessionId, session.SessionId, StringComparison.Ordinal))
            {
                found = index;
                break;
            }
        }

        if (found < 0)
        {
            if (_rows.TryGetValue(session.SessionId, out SessionRow? elsewhere))
            {
                // Listed under another workspace before: it leaves that group and keeps its row object.
                foreach (SessionGroup other in Groups)
                {
                    _ = other.Remove(elsewhere);
                }

                _ = elsewhere.Update(session);
                group.Insert(place, elsewhere);
                return;
            }

            var row = new SessionRow(session, now) { IsOpen = string.Equals(session.SessionId, _open, StringComparison.Ordinal) };
            _rows[session.SessionId] = row;
            group.Insert(place, row);
            return;
        }

        if (found != place)
        {
            group.Move(found, place);
        }

        _ = group[place].Update(session);
    }
}
