namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// Whether the desktop has greeted a data directory (the welcome of 2026-12-12): one small file in its desktop folder, beside the display
/// preferences, written whole to a file of its own and then moved into place, so that a stop mid-write leaves no half of it. An existing
/// installation, one with sessions, counts as greeted and is marked so; a file that cannot be written is let go, and the window keeps the
/// fact for the rest of its run.
/// </summary>
public static class Greeting
{
    /// <summary>The file in <paramref name="dataDirectory"/>'s desktop folder.</summary>
    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "desktop", "greeted.txt");

    /// <summary>Whether <paramref name="file"/> says the desktop has greeted; a data directory with <paramref name="sessions"/> is marked greeted.</summary>
    public static bool Greeted(string file, int sessions)
    {
        if (File.Exists(file))
        {
            return true;
        }

        if (sessions > 0)
        {
            Mark(file);
            return true;
        }

        return false;
    }

    /// <summary>Keeps the fact that the desktop has greeted; false when it could not be written.</summary>
    public static bool Mark(string file)
    {
        string written = file + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(written, "greeted=True\n");
            File.Move(written, file, overwrite: true);
            return true;
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // Not kept: the window remembers it for this run.
            return false;
        }
    }
}
