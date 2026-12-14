#if DEBUG
using System.Globalization;
using System.Text;

namespace Ag1.Desktop;

/// <summary>
/// A debug build's tally of how long the transcript's views take to bind and to measure, by kind of block, for the scroll recorder
/// (<see cref="ScrollProbe"/>). Counted only while a recording runs.
/// </summary>
internal static class ProbeTimes
{
    private static readonly Dictionary<string, (int Count, double Total, double Most)> Times = new(StringComparer.Ordinal);

    /// <summary>Whether a recording runs.</summary>
    public static bool On { get; set; }

    /// <summary>The layout's own passes since the last frame recorded, in milliseconds (binding and measuring the blocks included).</summary>
    public static double Passes { get; private set; }

    /// <summary>Counts <paramref name="ms"/> milliseconds spent on <paramref name="what"/>; a <c>pass</c> also counts towards <see cref="Passes"/>.</summary>
    public static void Add(string what, double ms)
    {
        if (!On)
        {
            return;
        }

        (int count, double total, double most) = Times.TryGetValue(what, out (int, double, double) known) ? known : (0, 0, 0);
        Times[what] = (count + 1, total + ms, Math.Max(most, ms));
        if (what.StartsWith("pass ", StringComparison.Ordinal))
        {
            Passes += ms;
        }
    }

    /// <summary>The layout's passes since the last call, and a fresh start.</summary>
    public static double TakePasses()
    {
        double passes = Passes;
        Passes = 0;
        return passes;
    }

    /// <summary>The tally so far, one line a kind, and a fresh start.</summary>
    public static string Take()
    {
        var text = new StringBuilder();
        foreach ((string what, (int count, double total, double most)) in Times.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            text.Append(CultureInfo.InvariantCulture, $"{what}\tcount={count}\tmeanMs={total / count:F3}\tmostMs={most:F3}\ttotalMs={total:F1}\n");
        }

        Times.Clear();
        return text.ToString();
    }
}
#endif
