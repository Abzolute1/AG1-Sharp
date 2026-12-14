using System.Collections.ObjectModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>The session list's rows kept equal to the Host's list without flicker (C13); moved out of the shell's view model (C28).</summary>
internal static class SessionRows
{
    /// <summary>
    /// Makes <paramref name="rows"/> equal to <paramref name="wanted"/>, changing only the rows that changed: a row no
    /// longer wanted is removed, a new one is inserted, a moved one is moved and a changed one is replaced. The rows that
    /// stay are the same objects, so a refresh neither flickers nor loses the selection.
    /// </summary>
    internal static void Reconcile(ObservableCollection<SessionItem> rows, IReadOnlyList<SessionItem> wanted)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(wanted);
        for (int index = rows.Count - 1; index >= 0; index--)
        {
            if (IndexOf(wanted, rows[index].SessionId, 0) < 0)
            {
                rows.RemoveAt(index);
            }
        }

        for (int index = 0; index < wanted.Count; index++)
        {
            int found = IndexOf(rows, wanted[index].SessionId, index);
            if (found < 0)
            {
                rows.Insert(index, wanted[index]);
                continue;
            }

            if (found != index)
            {
                rows.Move(found, index);
            }

            if (rows[index] != wanted[index])
            {
                rows[index] = wanted[index];
            }
        }
    }

    private static int IndexOf(IReadOnlyList<SessionItem> sessions, string sessionId, int from)
    {
        for (int index = from; index < sessions.Count; index++)
        {
            if (string.Equals(sessions[index].SessionId, sessionId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }
}
