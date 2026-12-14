using System.Globalization;

namespace Ag1.Cli.Commands;

/// <summary>A duration as the commands print it (2026-12-10): milliseconds below a second, then seconds, minutes and hours.</summary>
internal static class Durations
{
    /// <summary><c>850 ms</c>, <c>4.2 s</c>, <c>3 min 05 s</c> or <c>1 h 32 min</c>.</summary>
    public static string Text(long milliseconds)
    {
        long ms = Math.Max(0, milliseconds);
        return ms switch
        {
            < 1_000 => string.Create(CultureInfo.InvariantCulture, $"{ms} ms"),
            < 60_000 => string.Create(CultureInfo.InvariantCulture, $"{ms / 1_000d:0.0} s"),
            < 3_600_000 => string.Create(CultureInfo.InvariantCulture, $"{ms / 60_000} min {ms / 1_000 % 60:00} s"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{ms / 3_600_000} h {ms / 60_000 % 60:00} min"),
        };
    }

    /// <summary>An offset from the start of a run as a clock: <c>0:04:07</c>.</summary>
    public static string Clock(long milliseconds)
    {
        long seconds = Math.Max(0, milliseconds) / 1_000;
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3_600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }
}
