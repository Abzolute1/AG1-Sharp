namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Where the Host's words of a turn put its steps: each step after as many calls as the steps before it made. A streamed piece
/// at a place is the Host's once a recorded step there has its kind of content; a streamed call is once the Host records that
/// many calls.
/// </summary>
internal sealed class TurnPlaces
{
    private readonly HashSet<int> _texts = [];
    private readonly HashSet<int> _thoughts = [];
    private readonly List<bool> _running = [];

    private TurnPlaces()
    {
    }

    /// <summary>How many calls the Host recorded.</summary>
    public int Calls => _running.Count;

    public static TurnPlaces Of(TurnItem? record)
    {
        var places = new TurnPlaces();
        foreach (AnswerItem answer in record?.Answers ?? [])
        {
            if (answer.HasBody)
            {
                places._texts.Add(places.Calls);
            }

            if (answer.HasThinking)
            {
                places._thoughts.Add(places.Calls);
            }

            places._running.AddRange(answer.CallItems.Select(static call => call.IsRunning));
        }

        return places;
    }

    /// <summary>Whether the Host's words hold a streamed piece of <paramref name="kind"/> placed after <paramref name="position"/> calls.</summary>
    public bool Holds(LiveStream.EntryKind kind, int position) => kind switch
    {
        LiveStream.EntryKind.Text => _texts.Contains(position),
        LiveStream.EntryKind.Thinking => _thoughts.Contains(position),
        _ => position < Calls,
    };

    /// <summary>Whether the Host's words show call <paramref name="index"/> still running.</summary>
    public bool IsRunning(int index) => index < _running.Count && _running[index];
}
