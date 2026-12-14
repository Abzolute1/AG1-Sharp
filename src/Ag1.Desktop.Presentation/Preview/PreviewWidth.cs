namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The workspaces whose preview the owner gave the whole window (P9.0b, plan revision 179), so that the next board or page opened in one
/// of them opens as wide again. Kept by the desktop in <c>desktop\preview-wide.txt</c> under the data directory, one workspace id a line;
/// a file that cannot be read keeps nothing, a line that is no workspace id is ignored, and nothing in it reaches the Host.
/// </summary>
public sealed class PreviewWidth
{
    /// <summary>The most workspaces kept; the oldest choice goes first.</summary>
    public const int MostKept = 200;

    private readonly string? _file;
    private readonly List<string> _wide;

    private PreviewWidth(string? file, List<string> wide)
    {
        _file = file;
        _wide = wide;
    }

    /// <summary>The choices kept in <paramref name="file"/>; none when it is missing or unreadable.</summary>
    public static PreviewWidth Load(string file)
    {
        var wide = new List<string>();
        try
        {
            wide.AddRange(File.ReadLines(file).Where(IsWorkspaceId).Distinct(StringComparer.Ordinal).TakeLast(MostKept));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            // Nothing is kept: every preview opens beside the chat.
        }

        return new PreviewWidth(file, wide);
    }

    /// <summary>Choices kept nowhere, for a test or a window without a data directory.</summary>
    public static PreviewWidth InMemory() => new(file: null, []);

    /// <summary>The file of the current user's choices: <c>desktop\preview-wide.txt</c> in the data directory.</summary>
    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "desktop", "preview-wide.txt");

    /// <summary>Whether the preview of <paramref name="workspace"/> takes the whole window.</summary>
    public bool IsWide(string? workspace) => workspace is not null && _wide.Contains(workspace, StringComparer.Ordinal);

    /// <summary>Keeps whether the preview of <paramref name="workspace"/> takes the whole window; a workspace without an id keeps nothing.</summary>
    public void Set(string? workspace, bool wide)
    {
        if (workspace is null || !IsWorkspaceId(workspace) || wide == IsWide(workspace))
        {
            return;
        }

        if (wide)
        {
            _wide.Add(workspace);
            if (_wide.Count > MostKept)
            {
                _wide.RemoveAt(0);
            }
        }
        else
        {
            _ = _wide.Remove(workspace);
        }

        Save();
    }

    private static bool IsWorkspaceId(string line) => line.Length is > 0 and <= 64 && line.All(static letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-');

    private void Save()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, string.Concat(_wide.Select(static id => id + "\n")));
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // The choice holds for this run; it is not kept.
        }
    }
}
