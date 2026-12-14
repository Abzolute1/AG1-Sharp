using System.Globalization;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// What the session view remembers (Session-v11: "remembers what was open"): which parts of the panel the user left open, and that Full access was confirmed once; kept in a small file of its own beside
/// the display preferences: the Context breakdown (open at first, as the board shows it) and the Changes list. A missing or unreadable
/// file reads as the defaults; a write that fails is let go, as the panel works the same without it.
/// </summary>
public sealed class PanelMemory
{
    private readonly string? _file;
    private bool _contextOpen = true;
    private bool _changesOpen;
    private bool _fullAccess;

    private PanelMemory(string? file) => _file = file;

    /// <summary>Whether the Context breakdown is open.</summary>
    public bool ContextOpen
    {
        get => _contextOpen;
        set
        {
            _contextOpen = value;
            Save();
        }
    }

    /// <summary>Whether the Changes list is open.</summary>
    public bool ChangesOpen
    {
        get => _changesOpen;
        set
        {
            _changesOpen = value;
            Save();
        }
    }

    /// <summary>Whether the owner has confirmed Full access once; it is not asked again.</summary>
    public bool FullAccessConfirmed
    {
        get => _fullAccess;
        set
        {
            _fullAccess = value;
            Save();
        }
    }

    /// <summary>The file in <paramref name="dataDirectory"/>'s desktop folder.</summary>
    public static string FileIn(string dataDirectory) => Path.Combine(dataDirectory, "desktop", "panel.txt");

    /// <summary>What <paramref name="file"/> holds, or the defaults; null keeps it in memory only.</summary>
    public static PanelMemory Load(string? file)
    {
        var memory = new PanelMemory(file);
        if (file is null)
        {
            return memory;
        }

        try
        {
            foreach (string line in File.Exists(file) ? File.ReadAllLines(file) : [])
            {
                string[] parts = line.Split('=', 2);
                if (parts.Length == 2 && bool.TryParse(parts[1], out bool open))
                {
                    if (string.Equals(parts[0], "context.open", StringComparison.Ordinal))
                    {
                        memory._contextOpen = open;
                    }
                    else if (string.Equals(parts[0], "changes.open", StringComparison.Ordinal))
                    {
                        memory._changesOpen = open;
                    }
                    else if (string.Equals(parts[0], "fullaccess.confirmed", StringComparison.Ordinal))
                    {
                        memory._fullAccess = open;
                    }
                }
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            // The defaults.
        }

        return memory;
    }

    private void Save()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, string.Create(CultureInfo.InvariantCulture, $"context.open={_contextOpen}\nchanges.open={_changesOpen}\nfullaccess.confirmed={_fullAccess}\n"));
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // Not kept; the panel works the same.
        }
    }
}
