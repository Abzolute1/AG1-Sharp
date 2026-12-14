using System.Text.RegularExpressions;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The quiet hint under the composer's folder line (plan revision 150; the owner's "inside C:\Users\…\2d-test" of 2026-12-04): while a
/// chat has no turn, a first message that names an existing folder on this PC outside the chat's folder is offered as the place to work
/// instead. A path is found quoted, or bare with spaces in it, where the longest run of its words that is a folder wins; a file, a
/// network path, a folder that does not exist, one inside the chat's folder and one the Host would refuse give no hint. Only the click
/// on the hint switches.
/// </summary>
public static partial class FolderHints
{
    /// <summary>How many shorter readings of one bare path are tried, at most.</summary>
    private const int MostReadings = 16;

    /// <summary>
    /// Each folder <paramref name="text"/> may name, in the order it names them: for each, its readings, the longest first (a bare path with
    /// spaces may end at any of its spaces).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Mentions(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var found = new List<(int At, IReadOnlyList<string> Readings)>();
        var quoted = new List<(int Start, int End)>();
        foreach (Match match in Quoted().Matches(text))
        {
            string path = match.Groups["path"].Value.Trim();
            found.Add((match.Index, [path]));
            quoted.Add((match.Index, match.Index + match.Length));
        }

        foreach (Match match in Bare().Matches(text))
        {
            if (!quoted.Any(span => match.Index >= span.Start && match.Index < span.End) && Readings(match.Value) is { Count: > 0 } readings)
            {
                found.Add((match.Index, readings));
            }
        }

        return [.. found.OrderBy(static mention => mention.At).Select(static mention => mention.Readings)];
    }

    /// <summary>
    /// The folder to offer for <paramref name="text"/>, in full; null when there is none. The first mention whose reading
    /// <paramref name="isLocalFolder"/> takes, that lies outside <paramref name="workspacePath"/> and that <paramref name="places"/> does
    /// not refuse. Reads the file system through <paramref name="isLocalFolder"/> and the verdict: call it off the window's thread.
    /// </summary>
    public static string? Find(string text, string workspacePath, Func<string, bool> isLocalFolder, BroadPlaces places)
    {
        ArgumentNullException.ThrowIfNull(isLocalFolder);
        ArgumentNullException.ThrowIfNull(places);
        foreach (IReadOnlyList<string> readings in Mentions(text))
        {
            string? folder = readings.Select(static reading => FolderPaths.Normal(reading)).FirstOrDefault(isLocalFolder);
            if (folder is not null && !Inside(folder, workspacePath ?? string.Empty) && BroadFolders.Judge(folder, places).Verdict != FolderVerdict.Refused)
            {
                return folder;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a folder that exists on a drive of this PC: not a file, not a network path or drive. A cheap test
    /// of the file system: call it off the window's thread.
    /// </summary>
    public static bool IsLocalFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            DriveType kind = new DriveInfo(Path.GetPathRoot(path)!).DriveType;
            return kind is not (DriveType.Network or DriveType.NoRootDirectory or DriveType.Unknown) && Directory.Exists(path);
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether <paramref name="folder"/> is the chat's folder or lies inside it, as named or in its final form.</summary>
    private static bool Inside(string folder, string workspace) =>
        workspace.Length > 0 && (FolderPaths.IsOrIsInside(folder, workspace) || FolderPaths.IsOrIsInside(FolderPaths.Final(folder), FolderPaths.Final(workspace)));

    /// <summary>A bare path's readings: the whole run, then shorter ones ending at each space before it, without the sentence's punctuation.</summary>
    private static List<string> Readings(string run)
    {
        var readings = new List<string>();
        for (int end = run.Length; end > 2 && readings.Count < MostReadings; end = run.LastIndexOfAny([' ', '\t'], end - 1) is int space and > 2 ? space : 0)
        {
            string reading = run[..end].TrimEnd(' ', '\t', '.', ',', ';', '!', ')', ']', '}', '\'', '’');
            if (reading.Length > 2 && !readings.Contains(reading, StringComparer.OrdinalIgnoreCase))
            {
                readings.Add(reading);
            }
        }

        return readings;
    }

    /// <summary>A path in quotes, straight or curly, or in back quotes.</summary>
    [GeneratedRegex(@"[""“‘'`](?<path>[A-Za-z]:[\\/][^""“”‘’'`\r\n]*)[""”’'`]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Quoted();

    /// <summary>A bare path: a drive letter, a separator, and the rest of the line up to a quote, a character no path holds, or another drive's path.</summary>
    [GeneratedRegex(@"(?<![\w\\/:])[A-Za-z]:[\\/](?:(?!\s+[A-Za-z]:[\\/])[^\r\n""“”`<>|?*])*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Bare();
}
