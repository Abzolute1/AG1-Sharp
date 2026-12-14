using System.Globalization;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Sizes, speeds and times in the words Settings shows them in (LocalModels-v11): "21.4 GB", "3.12 of 7.40 GB", "41.8 MB/s",
/// "about 2 min left", "38s". Decimal units, as Windows' Explorer shows a download's speed and as a model's publisher states its size;
/// numbers in the invariant form so the figures line up in tabular digits.
/// </summary>
public static class Measures
{
    private const double Kilo = 1_000;
    private const double Mega = 1_000_000;
    private const double Giga = 1_000_000_000;

    /// <summary>A size: "780 MB", "21.4 GB"; bytes and kilobytes under a megabyte.</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 0 => "unknown size",
        < (long)Kilo => bytes.ToString(CultureInfo.InvariantCulture) + " bytes",
        < (long)Mega => Format(bytes / Kilo, 0) + " KB",
        < (long)Giga => Format(bytes / Mega, 0) + " MB",
        _ => Format(bytes / Giga, 1) + " GB",
    };

    /// <summary>Progress of a size, both in the larger's unit with two decimals for gigabytes: "3.12 of 7.40 GB".</summary>
    public static string Of(long done, long? total)
    {
        if (total is not { } whole || whole <= 0)
        {
            return Size(done) + " so far";
        }

        return whole >= Giga
            ? Format(done / Giga, 2) + " of " + Format(whole / Giga, 2) + " GB"
            : Format(done / Mega, 0) + " of " + Format(whole / Mega, 0) + " MB";
    }

    /// <summary>The share done, whole percent as English writes it: "42%"; empty while the total is unknown.</summary>
    public static string Percent(long done, long? total) =>
        total is { } whole && whole > 0 ? ((int)Math.Floor(Math.Clamp(done / (double)whole, 0, 1) * 100)).ToString(CultureInfo.InvariantCulture) + "%" : string.Empty;

    /// <summary>The fraction done, 0 to 1; 0 while the total is unknown.</summary>
    public static double Fraction(long done, long? total) => total is { } whole && whole > 0 ? Math.Clamp(done / (double)whole, 0, 1) : 0;

    /// <summary>A speed: "41.8 MB/s", "820 KB/s"; empty when nothing moves.</summary>
    public static string Speed(double bytesPerSecond) => bytesPerSecond switch
    {
        <= 0 => string.Empty,
        < Mega => Format(bytesPerSecond / Kilo, 0) + " KB/s",
        _ => Format(bytesPerSecond / Mega, 1) + " MB/s",
    };

    /// <summary>
    /// The time left, rounded as a person says it: "about 38s left", "about 2 min left" (for 1 min 42 s), "about 1 h 12 min left", "a few
    /// seconds left"; empty when unknown.
    /// </summary>
    public static string Left(double? seconds)
    {
        if (seconds is not { } left || double.IsNaN(left) || left < 0)
        {
            return string.Empty;
        }

        return left < 5 ? "a few seconds left" : "about " + Duration(TimeSpan.FromSeconds(left)) + " left";
    }

    /// <summary>
    /// A duration as Settings writes it: whole seconds under a minute ("38s"), whole minutes under an hour ("4 min", rounded), then
    /// hours and minutes ("1 h 12 min", "3 h").
    /// </summary>
    public static string Duration(TimeSpan span)
    {
        double seconds = Math.Max(0, span.TotalSeconds);
        if (seconds < 59.5)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (int)Math.Round(seconds, MidpointRounding.AwayFromZero))}s");
        }

        int minutes = (int)Math.Round(seconds / 60, MidpointRounding.AwayFromZero);
        return minutes < 60
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes} min")
            : minutes % 60 == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{minutes / 60} h")
                : string.Create(CultureInfo.InvariantCulture, $"{minutes / 60} h {minutes % 60} min");
    }

    /// <summary>A count with thousands grouped: "262,144".</summary>
    public static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Format(double value, int decimals) => value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
