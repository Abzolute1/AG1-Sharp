namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// How long the shell waits before each attempt to connect again after the Host went away (audit D16): half a second first, as a
/// Host that restarts is back at once, then twice as long each time, up to 15 seconds, for as long as the window is open.
/// </summary>
public static class ReconnectPolicy
{
    /// <summary>The longest wait between two attempts.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);

    /// <summary>After this many failed attempts the shell offers to start the Host, as one that crashed does not come back by itself.</summary>
    public const int OfferStartAfter = 3;

    /// <summary>The wait before attempt <paramref name="attempt"/>, counted from 0.</summary>
    public static TimeSpan Delay(int attempt) => attempt switch
    {
        < 0 => TimeSpan.Zero,
        > 5 => Longest,
        _ => TimeSpan.FromMilliseconds(Math.Min(500 * (1 << attempt), Longest.TotalMilliseconds)),
    };
}
