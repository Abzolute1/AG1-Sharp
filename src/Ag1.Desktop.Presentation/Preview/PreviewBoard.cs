using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The mockup board the pane shows (design spec P9.0b, plan revision 177): its folder and address, what it last said of its frames,
/// and what the desktop knows of each frame that the board cannot: how many script errors its document logged, and whether the file server
/// refused it. Read and written on the UI thread and by the browser's handlers, under one lock.
/// </summary>
public sealed class PreviewBoard
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _errors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _refused = new(StringComparer.OrdinalIgnoreCase);
    private BoardState? _state;

    /// <summary>A board of <paramref name="folder"/>, at <paramref name="address"/> on the session's file server.</summary>
    public PreviewBoard(string folder, Uri address)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(address);
        Folder = folder;
        Address = address;
    }

    /// <summary>The folder, its components joined by <c>/</c>; for the session's board of mockups, <c>.ag1s/mockups/SESSION</c>.</summary>
    public string Folder { get; }

    /// <summary>
    /// Whether this is the session's own board of the <c>mockup</c> tool's mockups (2026-12-10), whose frames the model and the owner
    /// name by the mockup's name, rather than a folder's.
    /// </summary>
    public bool IsMockups => BoardLayouts.MockupsSessionOf(Folder) is not null;

    /// <summary>What the board is called in the pane's header and in the model's answers: the folder with its slash, or "Mockups".</summary>
    public string Heading => IsMockups ? "Mockups" : Folder + "/";

    /// <summary>How a frame is named to the model and the owner: a folder's file as it is, a mockup by its name.</summary>
    public string NameOf(string file) => IsMockups && BoardLayouts.MockupNameOf(file) is { } name ? name : file;

    /// <summary>The board's own address.</summary>
    public Uri Address { get; }

    /// <summary>What the board last said; null before it first did.</summary>
    public BoardState? State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>The layout last kept by the Host, as it was sent, so that the same one is not sent twice.</summary>
    public string? Kept { get; set; }

    /// <summary>The board said where everything lies now.</summary>
    public void Said(BoardState state)
    {
        lock (_gate)
        {
            _state = state;
        }
    }

    /// <summary>The file of this board's mockup at <paramref name="address"/>, a document's whole address; null for any other address.</summary>
    public string? MockupOf(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || !string.Equals(uri.Authority, Address.Authority, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string path = Uri.UnescapeDataString(uri.AbsolutePath);
        string prefix = "/" + Folder + "/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string file = path[prefix.Length..];
        return BoardLayouts.IsMockupName(file) ? file : null;
    }

    /// <summary>The address of <paramref name="file"/>'s own document, opened alone at full size.</summary>
    public Uri AddressOf(string file) =>
        new(Address, "/" + string.Join('/', Folder.Split('/').Select(Uri.EscapeDataString)) + "/" + Uri.EscapeDataString(file));

    /// <summary>The file of the frame the model named, as the board shows it: its name, or its path in the workspace; null when none.</summary>
    public string? FrameOf(string? named)
    {
        if (named is null)
        {
            return null;
        }

        string name = named.Replace('\\', '/').TrimStart('/');
        string prefix = Folder + "/";
        name = name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : name;

        // On the session's board a mockup is named by its name, home, or as its frame's file, home.html.
        name = IsMockups && BoardLayouts.MockupNameOf(name) is null ? BoardLayouts.MockupFileOf(name) : name;
        return State?.Frames.FirstOrDefault(frame => frame.File.Equals(name, StringComparison.OrdinalIgnoreCase))?.File;
    }

    /// <summary>A document of <paramref name="file"/> started: what its last one logged is no longer its own.</summary>
    public void Loading(string file)
    {
        lock (_gate)
        {
            _ = _errors.Remove(file);
        }
    }

    /// <summary>The frame of <paramref name="file"/> logged an error.</summary>
    public void Failed(string file)
    {
        lock (_gate)
        {
            _errors[file] = _errors.GetValueOrDefault(file) + 1;
        }
    }

    /// <summary>The file server answered <paramref name="status"/> for <paramref name="file"/>'s document.</summary>
    public void Answered(string file, int status)
    {
        lock (_gate)
        {
            if (status >= 400)
            {
                _refused[file] = status;
            }
            else
            {
                _ = _refused.Remove(file);
            }
        }
    }

    /// <summary>The few words the board shows by each frame with a problem: a page that did not load, or its script errors.</summary>
    public IReadOnlyList<(string File, string Text)> Marks()
    {
        lock (_gate)
        {
            IEnumerable<string> files = _errors.Keys.Concat(_refused.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
            return [.. files.Select(file => (file, _refused.TryGetValue(file, out int status)
                ? string.Create(CultureInfo.InvariantCulture, $"did not load ({status})")
                : Errors(_errors.GetValueOrDefault(file))))];
        }
    }

    /// <summary>
    /// The board as the model reads it: the folder, how many mockups, the zoom, and one line for each frame with its file, title, size,
    /// whether it loaded, and how many script errors it logged.
    /// </summary>
    public string Text()
    {
        BoardState? state = State;
        var text = new StringBuilder();
        List<BoardFrameState> frames = state?.Frames.OrderBy(static frame => frame.File, StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        if (IsMockups)
        {
            return MockupsText(state, frames);
        }

        text.Append(CultureInfo.InvariantCulture, $"Board of {Folder}/: {frames.Count} {(frames.Count == 1 ? "mockup" : "mockups")}");
        if (state is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $", zoom {Math.Round(state.View.Zoom * 100)}%");
        }

        text.AppendLine(".");
        if (frames.Count == 0)
        {
            text.Append("The folder holds no .html or .svg file yet. Write one, such as ").Append(Folder).Append("/home.html, and it shows here.");
            return text.ToString();
        }

        lock (_gate)
        {
            foreach (BoardFrameState frame in frames)
            {
                text.Append(frame.File);
                if (frame.Title.Length > 0)
                {
                    text.Append(" \"").Append(frame.Title).Append('"');
                }

                text.Append(CultureInfo.InvariantCulture, $" {frame.Width:0}x{frame.Height:0}");
                text.Append(", ").Append(_refused.TryGetValue(frame.File, out int status)
                    ? string.Create(CultureInfo.InvariantCulture, $"did not load (the file server answered {status})")
                    : frame.Loaded ? "loaded" : "loading");
                int errors = _errors.GetValueOrDefault(frame.File);
                text.Append(", ").Append(errors == 0 ? "no console errors" : Errors(errors).Replace("script", "console", StringComparison.Ordinal));
                if (string.Equals(frame.File, state!.Selected, StringComparison.OrdinalIgnoreCase))
                {
                    text.Append(", selected by the user");
                }

                text.AppendLine();
            }
        }

        text.Append("Give frame: a file to read one frame with text, tree, console or script.");
        return text.ToString();
    }

    /// <summary>
    /// The session's board of mockups as the model reads it (2026-12-10): how many, the zoom, and one line for each mockup with its name,
    /// the version shown and how many there are, its title, size, whether it loaded, and its script errors.
    /// </summary>
    private string MockupsText(BoardState? state, List<BoardFrameState> frames)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"The mockup board: {frames.Count} {(frames.Count == 1 ? "mockup" : "mockups")}");
        if (state is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $", zoom {Math.Round(state.View.Zoom * 100)}%");
        }

        text.AppendLine(".");
        if (frames.Count == 0)
        {
            text.Append("It shows no mockup yet. Show one with the mockup tool.");
            return text.ToString();
        }

        foreach (BoardFrameState frame in frames)
        {
            text.Append(Line(frame));
            if (string.Equals(frame.File, state!.Selected, StringComparison.OrdinalIgnoreCase))
            {
                text.Append(", selected by the user");
            }

            text.AppendLine();
        }

        text.Append("Give frame: a mockup's name to read one with text, tree, console, script or picture.");
        return text.ToString();
    }

    /// <summary>
    /// One mockup of the session's board in a line: <c>home v2 of 2 "Home" 960x734, loaded, no script errors</c>; the version is the one the
    /// frame shows, which the owner may have stepped back from the latest.
    /// </summary>
    public string Line(BoardFrameState frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var line = new StringBuilder(NameOf(frame.File));
        if (frame.Version is { } version)
        {
            line.Append(CultureInfo.InvariantCulture, $" v{version}");
            if (version != frame.Versions)
            {
                line.Append(CultureInfo.InvariantCulture, $" of {frame.Versions}");
            }
        }

        if (frame.Title.Length > 0 && !string.Equals(frame.Title, NameOf(frame.File), StringComparison.Ordinal))
        {
            line.Append(" \"").Append(frame.Title).Append('"');
        }

        line.Append(CultureInfo.InvariantCulture, $" {frame.Width:0}x{frame.Height:0}");
        lock (_gate)
        {
            line.Append(", ").Append(_refused.TryGetValue(frame.File, out int status)
                ? string.Create(CultureInfo.InvariantCulture, $"did not load (the file server answered {status})")
                : frame.Loaded ? "loaded" : "loading");
            int errors = _errors.GetValueOrDefault(frame.File);
            line.Append(", ").Append(errors == 0 ? "no script errors" : Errors(errors));
        }

        return line.ToString();
    }

    private static string Errors(int count) => count == 1 ? "1 script error" : string.Create(CultureInfo.InvariantCulture, $"{count} script errors");
}
