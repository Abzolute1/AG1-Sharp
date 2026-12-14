using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>How <c>ag1s local</c> writes sizes, speeds, times and a download's progress line: plainly, in Windows' units.</summary>
internal static class LocalText
{
    private const double Gibibyte = 1024.0 * 1024 * 1024;
    private const double Mebibyte = 1024.0 * 1024;

    /// <summary><paramref name="bytes"/> as <c>9.8 GB</c> or <c>512 MB</c>.</summary>
    public static string Size(long bytes)
    {
        if (bytes >= Gibibyte)
        {
            double gb = bytes / Gibibyte;
            return Trim(gb.ToString(gb >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture)) + " GB";
        }

        double mb = Math.Max(0, bytes / Mebibyte);
        return Trim(mb.ToString(mb >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture)) + " MB";
    }

    /// <summary>A speed as <c>52.3 MB/s</c>.</summary>
    public static string Speed(double bytesPerSecond) => (bytesPerSecond / Mebibyte).ToString("0.0", CultureInfo.InvariantCulture) + " MB/s";

    /// <summary>A time left as <c>45 s</c>, <c>3 min 10 s</c> or <c>1 h 05 min</c>.</summary>
    public static string Duration(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(seconds)));
        return span.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours} h {span.Minutes:00} min")
            : span.TotalMinutes >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{span.Minutes} min {span.Seconds} s")
            : string.Create(CultureInfo.InvariantCulture, $"{span.Seconds} s");
    }

    /// <summary>A fit verdict in a few words, for a list.</summary>
    public static string Verdict(string verdict) => verdict switch
    {
        FitVerdicts.Gpu => "fits on the graphics card",
        FitVerdicts.Partial => "part on the processor, slower",
        FitVerdicts.Cpu => "processor only, slow",
        FitVerdicts.TooLarge => "too large for this PC",
        _ => "cannot estimate",
    };

    /// <summary>
    /// A download's progress on one line, at most <paramref name="width"/> characters:
    /// <c>Downloading  [#########-----------]  48%  4.1 GB of 8.6 GB  52.3 MB/s  1 min 30 s left</c>.
    /// </summary>
    public static string Progress(DownloadBody download, int width)
    {
        ArgumentNullException.ThrowIfNull(download);
        var line = new StringBuilder(Stage(download.Stage));
        if (download.FileCount > 1)
        {
            line.Append(CultureInfo.InvariantCulture, $" file {download.FileIndex} of {download.FileCount}");
        }

        if (download.BytesTotal is { } total && total > 0)
        {
            double share = Math.Clamp((double)download.BytesDone / total, 0, 1);
            const int bar = 24;
            int filled = (int)Math.Round(share * bar);
            line.Append("  [").Append('#', filled).Append('-', bar - filled).Append(']');
            line.Append(CultureInfo.InvariantCulture, $"  {share * 100,3:0}%  {Size(download.BytesDone)} of {Size(total)}");
        }
        else if (download.BytesDone > 0)
        {
            line.Append("  ").Append(Size(download.BytesDone));
        }

        if (download.BytesPerSecond > 0)
        {
            line.Append("  ").Append(Speed(download.BytesPerSecond));
        }

        if (download.SecondsLeft is { } left)
        {
            line.Append("  ").Append(Duration(left)).Append(" left");
        }

        string text = line.ToString();
        return text.Length <= width ? text : text[..Math.Max(0, width)];
    }

    /// <summary>A stage as a word starting with a capital.</summary>
    public static string Stage(string stage) => stage switch
    {
        DownloadStages.Resolving => "Finding the file",
        DownloadStages.Downloading => "Downloading",
        DownloadStages.Verifying => "Verifying",
        DownloadStages.Unpacking => "Unpacking",
        DownloadStages.Ready => "Ready",
        DownloadStages.Stopped => "Stopped",
        DownloadStages.Failed => "Failed",
        _ => stage,
    };

    private static string Trim(string number) => number.EndsWith(".0", StringComparison.Ordinal) ? number[..^2] : number;
}
