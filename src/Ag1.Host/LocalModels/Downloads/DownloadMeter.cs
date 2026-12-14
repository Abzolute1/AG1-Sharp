namespace Ag1.Host.LocalModels.Downloads;

/// <summary>
/// The speed of a download, steady enough to read: each sample's speed is taken over the last <see cref="Window"/> of samples, then
/// smoothed (<c>speed = 0.3 × new + 0.7 × previous</c>), so one slow second does not make the time left jump. With no bytes for a whole
/// window the speed is 0 and the time left unknown.
/// </summary>
internal sealed class DownloadMeter
{
    /// <summary>How far back a sample's speed looks.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private const double Smoothing = 0.3;

    private readonly Queue<(TimeSpan At, long Bytes)> _samples = new();
    private double _speed;

    /// <summary>The smoothed speed in bytes per second.</summary>
    public double BytesPerSecond => _speed;

    /// <summary>Notes that <paramref name="bytes"/> had been fetched at <paramref name="at"/> since the download began.</summary>
    public void Sample(TimeSpan at, long bytes)
    {
        _samples.Enqueue((at, bytes));
        while (_samples.Count > 2 && at - _samples.Peek().At > Window)
        {
            _samples.Dequeue();
        }

        (TimeSpan firstAt, long firstBytes) = _samples.Peek();
        double seconds = (at - firstAt).TotalSeconds;
        if (seconds <= 0)
        {
            return;
        }

        double now = Math.Max(0, bytes - firstBytes) / seconds;
        _speed = now == 0 ? 0 : _speed == 0 ? now : (Smoothing * now) + ((1 - Smoothing) * _speed);
    }

    /// <summary>The seconds left to fetch <paramref name="remaining"/> bytes at the speed now; null when the speed or the size is unknown.</summary>
    public double? SecondsLeft(long? remaining) => remaining is { } left && _speed > 0 ? Math.Ceiling(Math.Max(0, left) / _speed) : null;

    /// <summary>Forgets the samples, for a download that starts again.</summary>
    public void Reset()
    {
        _samples.Clear();
        _speed = 0;
    }
}
