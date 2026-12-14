using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The one live line at the end of an open turn (D-P8-65; the owner, 2026-12-04, after Codex): the single place that says what is
/// happening now, its words replaced in place and never repeated down the page. Its words come only from what the Host sends
/// (<see cref="LiveSource"/>); when nothing has come from the model for <see cref="Quiet"/>, it says so and for how long, and goes back
/// to the specific words as soon as anything arrives. A new meaning stays at least <see cref="MinShown"/> on screen before the next
/// replaces it, so that it can be read; a count or a size changes at once. The time on the line is the turn's, from its start: it never
/// restarts when the words change. While all it would say is that the model thinks and the turn's live reasoning is on screen, it is
/// silent (<see cref="IsHanded"/>): the reasoning's header says it, with the same mark and the same time (row D-P8-117; the owner,
/// 2026-12-05: "We can't have two thinks and two spinners.").
/// </summary>
public sealed partial class StatusBlock : TranscriptBlock
{
    /// <summary>
    /// How long without any output from the model before the line says it is waiting: streaming models send several tokens a second, so
    /// a gap this long is no pause between words, while a server's own short stalls (a cache reload, a slow network moment) stay under it.
    /// </summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(15);

    /// <summary>The least time a meaning stays on the line before the next one replaces it: long enough to read two or three words.</summary>
    public static readonly TimeSpan MinShown = TimeSpan.FromMilliseconds(350);

    private LiveText _base = new(LiveSource.Working, "Working", string.Empty);
    private DateTimeOffset _quietSince;
    private DateTimeOffset _headAt;
    private ThinkingBlock? _reasoning;
    private ThinkingBlock? _leader;

    internal StatusBlock(string turnId)
        : base(turnId, "status")
    {
    }

    /// <summary>Where its words come from.</summary>
    [ObservableProperty]
    public partial LiveSource Source { get; private set; }

    /// <summary>What happens, in plain words: "Writing index.html", "Thinking", "Waiting for the model".</summary>
    [ObservableProperty]
    public partial string Head { get; private set; } = "Working";

    /// <summary>A count or a size that goes with it ("48 KB", "7 of 11", "no output for 40s"); empty when none.</summary>
    [ObservableProperty]
    public partial string Detail { get; private set; } = string.Empty;

    /// <summary>The line's text: its words and, after a dot, their count or size.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = "Working";

    /// <summary>When the turn started; the time on the line counts from here and never restarts.</summary>
    [ObservableProperty]
    public partial DateTimeOffset Since { get; private set; }

    /// <summary>What a screen reader says, and announces as it changes: the words, not every count.</summary>
    [ObservableProperty]
    public partial string AutomationName { get; private set; } = "Working";

    /// <summary>When the words wanted now may replace those shown, once they have been shown long enough; null when none waits.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? DueAt { get; private set; }

    /// <summary>Whether the line is silent because the turn's live reasoning block says that the model thinks, in its header.</summary>
    [ObservableProperty]
    public partial bool IsHanded { get; private set; }

    /// <summary>The automation id of the line.</summary>
    public static string AutomationId => "conversation.live.now";

    /// <summary>The line at <paramref name="now"/>: it says it waits once the model was quiet long enough, and shows what waited its turn.</summary>
    public void Tick(DateTimeOffset now) => Apply(Wanted(now), now);

    /// <summary>
    /// The line for <paramref name="line"/>, the model quiet since <paramref name="quietSince"/>, the turn started at <paramref name="since"/>;
    /// <paramref name="reasoning"/> is the turn's reasoning block that arrives now, if any, which takes the line's words while they say only
    /// that the model thinks.
    /// </summary>
    internal void Show(LiveText line, DateTimeOffset quietSince, DateTimeOffset since, DateTimeOffset now, ThinkingBlock? reasoning = null)
    {
        _base = line;
        if (!ReferenceEquals(reasoning, _reasoning))
        {
            // The line follows whether the reasoning's header is in view, which its view says between the Host's events.
            if (_reasoning is { } old)
            {
                old.PropertyChanged -= OnReasoning;
            }

            _reasoning = reasoning;
            if (reasoning is { } arriving)
            {
                arriving.PropertyChanged += OnReasoning;
            }
        }

        _quietSince = quietSince;
        if (Since == default || since < Since)
        {
            // The first sight of the turn, or the journal's own start once it is read: never a restart.
            Since = since;
        }

        Apply(Wanted(now), now);
    }

    /// <summary>What the line wants to say at <paramref name="now"/>.</summary>
    private LiveText Wanted(DateTimeOffset now)
    {
        TimeSpan quiet = now - _quietSince;
        bool stalls = _base.Source is LiveSource.Working or LiveSource.Waiting or LiveSource.Retrying or LiveSource.Thinking or LiveSource.Answer or LiveSource.Drafting or LiveSource.Generating;
        return stalls && quiet >= Quiet
            ? new LiveText(LiveSource.Stalled, "Waiting for the model", "no output for " + WorkWords.Short((long)quiet.TotalMilliseconds))
            : _base;
    }

    private void Apply(LiveText wanted, DateTimeOffset now)
    {
        if (string.Equals(wanted.Head, Head, StringComparison.Ordinal))
        {
            // The same meaning: its count or size changes at once, without a fade.
            Set(wanted);
            DueAt = null;
        }
        else if (now - _headAt >= MinShown)
        {
            Set(wanted);
            _headAt = now;
            DueAt = null;
        }
        else
        {
            DueAt = _headAt + MinShown;
        }

        Hand();
    }

    private void Set(LiveText line)
    {
        Source = line.Source;
        Head = line.Head;
        Detail = line.Detail;
        Text = line.Detail.Length > 0 ? line.Head + " · " + line.Detail : line.Head;
        AutomationName = line.Head;
    }

    /// <summary>
    /// Hands the words "Thinking" and the turn's time to the reasoning that arrives, or takes them back: the reasoning leads exactly while
    /// the line says the model thinks and that reasoning is still arriving; in every other state the line speaks as it would. Words that
    /// wait their turn after a reasoning ended keep the line silent until they come, so that "Thinking" is never said twice.
    /// </summary>
    private void Hand()
    {
        bool thinking = Source == LiveSource.Thinking;
        ThinkingBlock? before = _leader;
        _leader = Leader(thinking, _reasoning);
        if (before is not null && !ReferenceEquals(before, _leader))
        {
            before.Lead(null);
        }

        // The header shows the line's own start, so the time goes on from where the line left it.
        bool leads = Lead(_leader, Since);
        IsHanded = leads || (thinking && IsHanded && DueAt is not null);
    }

    /// <summary>The reasoning that takes the line's words: the one that arrives, while the words say only that the model thinks.</summary>
    private static ThinkingBlock? Leader(bool thinking, ThinkingBlock? reasoning) => thinking && reasoning is { IsArriving: true, HeaderInView: true } ? reasoning : null;

    private void OnReasoning(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(ThinkingBlock.HeaderInView), StringComparison.Ordinal))
        {
            Hand();
        }
    }

    /// <summary>Lets <paramref name="leader"/> lead from <paramref name="since"/>; false when there is none.</summary>
    private static bool Lead(ThinkingBlock? leader, DateTimeOffset since)
    {
        if (leader is null)
        {
            return false;
        }

        leader.Lead(since);
        return true;
    }
}
