namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The greeting lines shown last (2026-12-12), newest last, so that the start does not repeat itself, across restarts too: kept in a
/// small file in the desktop folder beside <c>greeted.txt</c>, one line each, written whole to a file of its own and moved into place.
/// A missing, unreadable or damaged file reads as no history; a write that fails is let go, and this run still remembers.
/// </summary>
public sealed class GreetingHistory
{
    /// <summary>How many of the last lines are not shown again.</summary>
    public const int Kept = 8;

    private const int LongestLine = 200;

    private readonly string? _file;
    private readonly List<string> _recent;

    private GreetingHistory(string? file, List<string> recent) => (_file, _recent) = (file, recent);

    /// <summary>The lines shown last, oldest first.</summary>
    public IReadOnlyList<string> Recent => _recent;

    /// <summary>The file in <paramref name="dataDirectory"/>'s desktop folder.</summary>
    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "desktop", "greetings-recent.txt");

    /// <summary>What <paramref name="file"/> holds, or no history; null keeps it in memory only.</summary>
    public static GreetingHistory Load(string? file)
    {
        var recent = new List<string>();
        if (file is not null)
        {
            try
            {
                foreach (string line in File.Exists(file) ? File.ReadAllLines(file) : [])
                {
                    if (line.Length is > 0 and <= LongestLine && !line.Any(char.IsControl))
                    {
                        recent.Add(line);
                    }
                }
            }
            catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
            {
                recent.Clear();
            }
        }

        return new GreetingHistory(file, recent.Count > Kept ? recent[^Kept..] : recent);
    }

    /// <summary>Keeps <paramref name="line"/> as the newest shown.</summary>
    public void Add(string line)
    {
        _recent.Add(line);
        if (_recent.Count > Kept)
        {
            _recent.RemoveRange(0, _recent.Count - Kept);
        }

        if (_file is null)
        {
            return;
        }

        string written = _file + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(written, string.Concat(_recent.Select(static shown => shown + "\n")));
            File.Move(written, _file, overwrite: true);
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // Not kept: this run still remembers.
        }
    }
}
