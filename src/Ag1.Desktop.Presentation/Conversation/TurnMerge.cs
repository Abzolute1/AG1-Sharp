using System.Collections.ObjectModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>The Host's words of the turns read, put among those shown by id (<see cref="ConversationViewModel.Turns"/>).</summary>
internal static class TurnMerge
{
    /// <summary>
    /// Puts <paramref name="read"/>'s turns among those shown, by id: a turn not yet shown is inserted in sequence order,
    /// an open one that moved on is replaced, and the rest stay the same objects.
    /// </summary>
    public static void Into(ObservableCollection<TurnItem> shown, IReadOnlyList<TurnItem> read)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(read);
        foreach (TurnItem turn in read)
        {
            int at = IndexOf(shown, turn.TurnId);
            if (at >= 0)
            {
                if (shown[at].Version != turn.Version || shown[at].IsOpen)
                {
                    shown[at] = turn;
                }

                continue;
            }

            int insert = shown.Count;
            while (insert > 0 && shown[insert - 1].Seq > turn.Seq)
            {
                insert--;
            }

            shown.Insert(insert, turn);
        }
    }

    private static int IndexOf(ObservableCollection<TurnItem> shown, string turnId)
    {
        for (int index = shown.Count - 1; index >= 0; index--)
        {
            if (string.Equals(shown[index].TurnId, turnId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }
}
