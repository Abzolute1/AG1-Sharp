namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The follow rule's decisions, apart from the scroller (AC-6.12; design notes C32; the scroll fix of 2026-12-04).
/// A transcript follows what arrives until the reader moves away from its end, and follows again when the reader comes back to it. Only
/// the reader moves away: a change of the view that came with a change of the content's height and with no hand of the reader on the
/// view is the layout keeping the reader's place (an anchor correction, a view held at a new end), and decides nothing either way.
/// </summary>
public sealed class Following
{
    /// <summary>How near the end a reader who scrolls back down counts as being at it.</summary>
    public const double Near = 8;

    /// <summary>Whether the view follows what arrives.</summary>
    public bool IsFollowing { get; private set; } = true;

    /// <summary>The reader asked to go up, by wheel or key: a follower lets go at once. True when that changed anything.</summary>
    public bool ReaderWentUp() => Set(following: false);

    /// <summary>The reader asked for the end, or opened another session: the view follows again. True when that changed anything.</summary>
    public bool Resume() => Set(following: true);

    /// <summary>
    /// The view is about to stand at <paramref name="offset"/> of <paramref name="scrollable"/>. A follower lets go when the view leaves the
    /// end by the reader's doing: their hand was on the view, or the content's height did not change, so nothing but a request moved it.
    /// True when that changed anything.
    /// </summary>
    public bool Moving(double offset, double scrollable, bool readerHand, bool contentChanged) =>
        IsFollowing && offset < scrollable - 1 && (readerHand || !contentChanged) && Set(following: false);

    /// <summary>
    /// The view came to rest at <paramref name="offset"/> of <paramref name="scrollable"/>. A reader who brought it to the end follows again;
    /// a view the layout alone put there, by a change of the content's height with no hand on it, does not. True when that changed anything.
    /// </summary>
    public bool Settled(double offset, double scrollable, bool readerHand, bool contentChanged) =>
        !IsFollowing && offset >= scrollable - Near && (readerHand || !contentChanged) && Set(following: true);

    /// <summary>
    /// Consecutive wheel steps can reach the bottom before WinUI sends a final view change.
    /// Only a downward request at the actual end can start following during a movement.
    /// The wider near-end allowance belongs to a view that has already come to rest.
    /// </summary>
    public bool ReachedDuringScroll(double offset, double scrollable, bool towardEnd) =>
        !IsFollowing && towardEnd && scrollable > 0 && offset >= scrollable - 0.5 && Set(following: true);

    private bool Set(bool following)
    {
        bool changed = IsFollowing != following;
        IsFollowing = following;
        return changed;
    }
}
