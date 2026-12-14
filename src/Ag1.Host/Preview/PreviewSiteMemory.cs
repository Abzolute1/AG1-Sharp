using Ag1.Domain.Ids;

namespace Ag1.Host.Preview;

/// <summary>
/// The sites the user allowed a folder's previews to load from in Standard (plan revision 167, row D-P8-90), kept in
/// <c>preview-sites.txt</c> in the data directory, one folder and origin to a line, so that a site is asked about once for each folder.
/// </summary>
internal sealed class PreviewSiteMemory
{
    /// <summary>The file's name in the data directory.</summary>
    public const string FileName = "preview-sites.txt";

    private const int MostLines = 4_096;

    private readonly string _path;
    private readonly Lock _gate = new();
    private HashSet<string>? _lines;

    public PreviewSiteMemory(string dataDirectory) => _path = Path.Combine(dataDirectory, FileName);

    /// <summary>Whether the user allowed <paramref name="origin"/> for the folder <paramref name="workspace"/>.</summary>
    public bool Allows(WorkspaceId workspace, string origin)
    {
        lock (_gate)
        {
            return Lines().Contains(Line(workspace, origin));
        }
    }

    /// <summary>Keeps that the user allowed <paramref name="origin"/> for the folder <paramref name="workspace"/>.</summary>
    public void Allow(WorkspaceId workspace, string origin)
    {
        lock (_gate)
        {
            HashSet<string> lines = Lines();
            if (lines.Count >= MostLines || !lines.Add(Line(workspace, origin)))
            {
                return;
            }

            string temporary = _path + ".tmp";
            File.WriteAllLines(temporary, lines.Order(StringComparer.Ordinal));
            File.Move(temporary, _path, overwrite: true);
        }
    }

    private HashSet<string> Lines()
    {
        if (_lines is null)
        {
            try
            {
                _lines = new HashSet<string>(File.ReadLines(_path).Take(MostLines).Where(static line => line.Length > 0), StringComparer.Ordinal);
            }
            catch (Exception unread) when (unread is FileNotFoundException or DirectoryNotFoundException)
            {
                _lines = new HashSet<string>(StringComparer.Ordinal);
            }
        }

        return _lines;
    }

    private static string Line(WorkspaceId workspace, string origin) => TypedId.Format(workspace) + " " + origin;
}
