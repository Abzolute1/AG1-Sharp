using Ag1.Domain.Ports;

namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>
/// The spinner's score, a loop, as the reference has it (<c>build/icon/tesseract/preview.html</c>, the owner's timing of 2026-12-03):
/// a stiff quarter turn (520 ms), a rest (320 ms), another turn (520 ms), a rest (320 ms), the 4D fold (1,020 ms), a rest (620 ms).
/// Each turn picks one of the cube's three axes and a direction when it starts, and never the exact reverse of the turn before it,
/// which would read as a wobble. Turns ease <see cref="Firm"/>, the fold <see cref="Soft"/>; every move ends on the rest pose, the
/// app icon's. Time comes from the injected clock and chance from the injected source, so a test can step it. Times only go forward:
/// an earlier time is read as the latest one seen.
/// </summary>
public sealed class TesseractScore
{
    private static readonly (TesseractBeat Beat, long Ticks)[] Beats =
    [
        (TesseractBeat.Turn, TimeSpan.FromMilliseconds(520).Ticks),
        (TesseractBeat.Hold, TimeSpan.FromMilliseconds(320).Ticks),
        (TesseractBeat.Turn, TimeSpan.FromMilliseconds(520).Ticks),
        (TesseractBeat.Hold, TimeSpan.FromMilliseconds(320).Ticks),
        (TesseractBeat.Fold, TimeSpan.FromMilliseconds(1_020).Ticks),
        (TesseractBeat.Hold, TimeSpan.FromMilliseconds(620).Ticks),
    ];

    private static readonly long LoopTicks = Beats.Sum(static beat => beat.Ticks);

    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private long _started;
    private long _since;
    private TesseractTurn? _last;

    /// <summary>Starts the score at its first beat, now.</summary>
    public TesseractScore(IRandomSource random, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(time);
        _random = random;
        _time = time;
        Restart();
    }

    /// <summary>One loop of the score.</summary>
    public static TimeSpan Loop => TimeSpan.FromTicks(LoopTicks);

    /// <summary>The number of beats in a loop.</summary>
    public static int BeatCount => Beats.Length;

    /// <summary>The index of the beat under way, 0 to <see cref="BeatCount"/> - 1.</summary>
    public int BeatIndex { get; private set; }

    /// <summary>The beat under way.</summary>
    public TesseractBeat Beat => Beats[BeatIndex].Beat;

    /// <summary>The turn under way, or the last one.</summary>
    public TesseractTurn Turn { get; private set; }

    /// <summary>When the beat under way started, from the start of the score.</summary>
    public TimeSpan BeatStart => TimeSpan.FromTicks(_since);

    /// <summary>The kind of beat <paramref name="index"/> and how long it lasts.</summary>
    public static (TesseractBeat Beat, TimeSpan Length) BeatAt(int index) => (Beats[index].Beat, TimeSpan.FromTicks(Beats[index].Ticks));

    /// <summary>A firm move: quick to start, a hard stop, no bounce (quartic in and out).</summary>
    public static double Firm(double x) => x < 0.5 ? 8 * x * x * x * x : 1 - (Math.Pow((-2 * x) + 2, 4) / 2);

    /// <summary>A soft move, for the fold (cubic in and out).</summary>
    public static double Soft(double x) => x < 0.5 ? 4 * x * x * x : 1 - (Math.Pow((-2 * x) + 2, 3) / 2);

    /// <summary>The pose of beat <paramref name="beat"/> at <paramref name="progress"/> (0 to 1) of it, turning by <paramref name="turn"/>.</summary>
    public static TesseractPose PoseOf(TesseractBeat beat, TesseractTurn turn, double progress) => beat switch
    {
        TesseractBeat.Turn => new TesseractPose(0, turn.Axis, turn.Sign * Firm(progress) * TesseractPose.Quarter),
        TesseractBeat.Fold => new TesseractPose(Soft(progress) * TesseractPose.Quarter, -1, 0),
        _ => TesseractPose.Rest,
    };

    /// <summary>Starts again from the first beat, now: a turn begins at once from the rest pose.</summary>
    public void Restart()
    {
        _started = _time.GetTimestamp();
        (BeatIndex, _since) = (0, 0);
        Turn = Pick();
    }

    /// <summary>The pose now, by the injected clock.</summary>
    public TesseractPose Now() => At(_time.GetElapsedTime(_started));

    /// <summary>The pose at <paramref name="elapsed"/> from the start of the score.</summary>
    public TesseractPose At(TimeSpan elapsed)
    {
        long now = Math.Max(elapsed.Ticks, _since);

        // A long pause (the window was busy) skips whole loops at once; the next turn still never undoes the last one shown.
        if (now - _since >= LoopTicks)
        {
            _since += (now - _since) / LoopTicks * LoopTicks;
        }

        while (now - _since >= Beats[BeatIndex].Ticks)
        {
            _since += Beats[BeatIndex].Ticks;
            BeatIndex = (BeatIndex + 1) % Beats.Length;
            if (Beats[BeatIndex].Beat == TesseractBeat.Turn)
            {
                Turn = Pick();
            }
        }

        (TesseractBeat beat, long ticks) = Beats[BeatIndex];
        return PoseOf(beat, Turn, (now - _since) / (double)ticks);
    }

    /// <summary>A turn about a random axis in a random direction, never the reverse of the last.</summary>
    private TesseractTurn Pick()
    {
        Span<byte> chance = stackalloc byte[2];
        while (true)
        {
            _random.Fill(chance);

            // 255 is the one value that would favour one axis over the others.
            if (chance[0] == byte.MaxValue)
            {
                continue;
            }

            var turn = new TesseractTurn(chance[0] % 3, (chance[1] & 1) == 1 ? 1 : -1);
            if (_last is not { } last || !last.Reverses(turn))
            {
                _last = turn;
                return turn;
            }
        }
    }
}
