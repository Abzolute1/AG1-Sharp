using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The live decode speed of the session's running turn (the owner, 2026-12-05: "RAW live decode speed from the llama.cpp, not the
/// average"; row D-P8-114). It is read from the server's own counters, never from when chunks arrive: llama.cpp's cumulative
/// <c>predicted_n</c> and <c>predicted_ms</c> of each <c>turn.rate</c>, the tokens decoded over the last <see cref="Window"/> of the
/// server's decode time, reasoning tokens included. The figure is said by <see cref="Tick"/>, which the view calls every
/// <see cref="Pace"/>, never by a sample, so it changes about four times a second and never per token. When the counters stop
/// moving for longer than <see cref="Grace"/> the time since is added to the window's, so the figure falls, and after
/// <see cref="Gone"/> it goes; a new request (its counters start again), a tool that starts, a retry or the turn's end take it
/// away at once. A provider that sends no timings never sends a sample, so there is never a figure for it.
/// A server that gives its counters once, at the request's end (Strata, 2026-12-13), gives one sample: when that request ends its own
/// decode speed, <c>predicted_n</c> over <c>predicted_ms</c> by the server's clock, is said in the same place (<see cref="IsLast"/>) and
/// kept until the next request ends with a figure of its own, a live figure starts, or another session is opened (another speed).
/// </summary>
public sealed partial class DecodeSpeed : ObservableObject
{
    /// <summary>
    /// The trailing window, in the server's decode time: about thirty to sixty tokens at a local model's speed, steady to the first
    /// decimal, where one token's own interval jumps by tens of percent; and short enough that a real change shows within a second.
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    /// <summary>The least decode time the samples must span before a figure is said: less is a token or two, which reads wildly.</summary>
    public static readonly TimeSpan MinSpan = TimeSpan.FromMilliseconds(250);

    /// <summary>How long the counters may stand still before the figure falls: longer than a slow model's gap between tokens.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    /// <summary>How long the counters may stand still before the figure goes.</summary>
    public static readonly TimeSpan Gone = TimeSpan.FromSeconds(3);

    /// <summary>How often the view asks for the figure: about four times a second.</summary>
    public static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time;
    private readonly List<(int Generated, long Micros)> _samples = [];
    private string _turnId = string.Empty;
    private DateTimeOffset _moved;
    private string _last = string.Empty;

    /// <summary>A speed with no figure, which reads the time from <paramref name="time"/>.</summary>
    public DecodeSpeed(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>The figure, for example <c>43.2 tok/s</c>; empty when there is none to say.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>Whether <see cref="Text"/> is the last finished request's own speed, which the server gave once at its end, not a live figure.</summary>
    [ObservableProperty]
    public partial bool IsLast { get; private set; }

    /// <summary>Whether the server's counters are being followed, so the view should ask for the figure every <see cref="Pace"/>.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; private set; }

    /// <summary>
    /// The server's counters for turn <paramref name="turnId"/>'s request: <paramref name="generated"/> tokens decoded in
    /// <paramref name="generatingMicros"/>. Counters that fall start a new window (a new request); counters that did not move are
    /// not a sample; none is taken before the first token, while the server reads the prompt.
    /// </summary>
    public void Sample(string turnId, int generated, long generatingMicros)
    {
        if (!string.Equals(turnId, _turnId, StringComparison.Ordinal))
        {
            Restart();
            _turnId = turnId ?? string.Empty;
        }

        if (generated <= 0 || generatingMicros < 0)
        {
            return;
        }

        if (_samples.Count > 0)
        {
            (int lastGenerated, long lastMicros) = _samples[^1];
            if (generated < lastGenerated || generatingMicros < lastMicros)
            {
                // The counters began again: the turn's next request.
                Finish();
                _samples.Clear();
            }
            else if (generated == lastGenerated)
            {
                return;
            }
        }

        _samples.Add((generated, generatingMicros));
        _moved = _time.GetUtcNow();

        // The oldest sample kept is the newest at least a window before the last, so the window is whole once it can be.
        long from = generatingMicros - (long)Window.TotalMicroseconds;
        int drop = 0;
        while (drop + 2 < _samples.Count && _samples[drop + 1].Micros <= from)
        {
            drop++;
        }

        _samples.RemoveRange(0, drop);
        IsActive = true;
    }

    /// <summary>Says the figure now: the tokens of the window over its decode time, and any stall beyond <see cref="Grace"/>.</summary>
    public void Tick() => Say(Rate());

    /// <summary>
    /// The model's request ended or a new one began: the live figure goes until the counters move again. A request that gave its counters
    /// once, at its end, leaves its own speed said in its place.
    /// </summary>
    public void Restart()
    {
        Finish();
        _samples.Clear();
        IsActive = false;
        Say(null);
    }

    /// <summary>A request whose counters came once ends: its decode speed by the server's clock is kept; none when it gave no time.</summary>
    private void Finish()
    {
        if (_samples is [(int generated, long micros)] && generated > 0 && micros > 0)
        {
            _last = Figure(generated * 1_000_000.0 / micros);
        }
    }

    /// <summary>Says <paramref name="live"/>, which ends the kept figure; with none, the last finished request's, or nothing.</summary>
    private void Say(double? live)
    {
        if (live is not null)
        {
            _last = string.Empty;
        }

        IsLast = live is null && _last.Length > 0;
        Text = live is { } rate ? Figure(rate) : _last;
    }

    private static string Figure(double perSecond) => string.Create(CultureInfo.CurrentCulture, $"{perSecond:0.0} tok/s");

    /// <summary>The tokens per second of the window at this moment; null when there is nothing steady to say.</summary>
    internal double? Rate()
    {
        TimeSpan idle = _time.GetUtcNow() - _moved;
        if (_samples.Count < 2)
        {
            // One sample that stays alone is a request's whole counters, given at its end: said once it has stood still this long.
            if (_samples.Count == 1 && idle >= Gone)
            {
                Restart();
            }

            return null;
        }

        if (idle >= Gone)
        {
            Restart();
            return null;
        }

        (int firstGenerated, long firstMicros) = _samples[0];
        (int lastGenerated, long lastMicros) = _samples[^1];
        long span = lastMicros - firstMicros;
        if (span < (long)MinSpan.TotalMicroseconds)
        {
            return null;
        }

        long stalled = idle > Grace ? (long)(idle - Grace).TotalMicroseconds : 0;
        return (lastGenerated - firstGenerated) * 1_000_000.0 / (span + stalled);
    }
}
