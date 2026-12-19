namespace Ag1.Probe.Run;

/// <summary>
/// What a run tells whoever started it while it is still going: one line on standard output per probe that has
/// reported, and one when P6's hook is in place. The results themselves are in the output file; this is only so
/// that the harness can wait for a moment instead of watching a file.
/// </summary>
internal static class Progress
{
    /// <summary>The line that says the hook of P6 is registered and listening from now on.</summary>
    public const string Watching = "P6:watching";

    /// <summary>The measurement that needs the observer's counter baseline before it starts.</summary>
    public const string MeasuredRow = "N6";

    /// <summary>The line that asks the observer to take its baseline.</summary>
    public const string Measuring = "N6:ready";

    /// <summary>The one byte the observer writes when the baseline is available.</summary>
    public const byte Observing = 1;

    /// <summary>Never begin the measurement without the observer. Its launcher bounds the wait by the run's deadline.</summary>
    public static void WaitForObserver(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Report(Measuring);
        if (input.ReadByte() != Observing)
        {
            throw new InvalidDataException("The measurement observer did not confirm its baseline.");
        }
    }

    /// <summary>Writes one progress line and hands it on at once.</summary>
    public static void Report(string marker)
    {
        Console.Out.WriteLine(marker);
        Console.Out.Flush();
    }
}
