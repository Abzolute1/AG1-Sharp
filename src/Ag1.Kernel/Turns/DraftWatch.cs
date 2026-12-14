using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Turns;

/// <summary>
/// Tells the observer which tool call the model is writing while it writes it (D-P8-65), from the events of one attempt of a request:
/// a call once its first fragment or any later event arrives, then how much it has written at most four times a second, at once when
/// what it is aimed at becomes known, and once more when it is whole. A wire that delivers a call whole tells it once. Nothing is
/// journaled; the attempt's retry withdraws what it told.
/// </summary>
internal sealed class DraftWatch
{
    /// <summary>The shortest time between two notices of one call that differ only in their size.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    /// <summary>The most calls of one answer it follows at once; more are left unsaid.</summary>
    private const int MaxOpen = 64;

    private readonly ISessionObserver _observer;
    private readonly SessionId _session;
    private readonly TurnId _turn;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Draft> _open = new(StringComparer.Ordinal);
    private int _calls;

    public DraftWatch(ISessionObserver observer, SessionId session, TurnId turn, TimeProvider time)
    {
        _observer = observer;
        _session = session;
        _turn = turn;
        _time = time;
    }

    /// <summary>The member of a tool's arguments that says what it is aimed at, and whether its first line is enough; null for none.</summary>
    internal static (string Member, bool FirstLine)? MemberOf(string tool) => tool switch
    {
        "read" or "write" or "edit" or "ls" or "source_context" => ("path", false),
        "shell" or "job" => ("command", true),
        "grep" => ("pattern", false),
        "find" => ("glob", false),
        "web_search" => ("query", false),
        "web_fetch" => ("url", false),
        "todo" => ("op", false),
        _ => null,
    };

    /// <summary>Takes the next event of the attempt.</summary>
    public void See(ModelEvent one)
    {
        switch (one)
        {
            case ToolCallStart start when _open.Count < MaxOpen && !_open.ContainsKey(start.Id):
                _calls++;
                (string Member, bool FirstLine)? member = MemberOf(start.Name);
                _open[start.Id] = new Draft(start.Name, _calls, member is { } read ? new DraftTarget(read.Member, read.FirstLine) : null);

                // Told with the next event, which for a wire that sends a call whole is its arguments: one notice, not two.
                return;
            case ToolCallArgsDelta delta when _open.TryGetValue(delta.Id, out Draft? draft):
                draft.Chars += delta.Delta.Length;
                string? known = draft.Reader?.Target;
                draft.Reader?.Feed(delta.Delta);
                bool aimed = known is null && draft.Reader?.Target is not null;
                Tell(draft, force: aimed || !draft.Told);
                break;
            case ToolCallEnd end when _open.Remove(end.Id, out Draft? ended):
                Tell(ended, force: !ended.Told || ended.Chars != ended.ToldChars);
                break;
        }

        foreach (Draft waiting in _open.Values.Where(static draft => !draft.Told))
        {
            Tell(waiting, force: true);
        }
    }

    private void Tell(Draft draft, bool force)
    {
        long now = _time.GetTimestamp();
        if (!force && (draft.Chars == draft.ToldChars || _time.GetElapsedTime(draft.ToldAt, now) < Interval))
        {
            return;
        }

        draft.Told = true;
        draft.ToldAt = now;
        draft.ToldChars = draft.Chars;
        _observer.OnActivity(_session, _turn, new TurnActivity(TurnActivityStates.Drafting, draft.Tool, draft.Call, draft.Chars, draft.Reader?.Target));
    }

    private sealed class Draft(string tool, int call, DraftTarget? reader)
    {
        public string Tool { get; } = tool;

        public int Call { get; } = call;

        public DraftTarget? Reader { get; } = reader;

        public long Chars { get; set; }

        public bool Told { get; set; }

        public long ToldAt { get; set; }

        public long ToldChars { get; set; } = -1;
    }
}
