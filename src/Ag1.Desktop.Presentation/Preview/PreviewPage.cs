using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Preview;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The one page the preview shows (design spec P9.0, plan revision 167): whose chat opened it, its address on the session's file server
/// and that server's key, what its header says, and what happened in it since the model last read: its console, its requests, and what
/// was refused. The browser reports here; the desk reads and empties it with each answer. The user's own clicks and keys are not recorded:
/// the next read sees the page as they left it.
/// </summary>
public sealed partial class PreviewPage : ObservableObject
{
    /// <summary>The most lines of the console, or of the requests, kept between two reads; older ones are dropped and counted.</summary>
    public const int MostLines = 300;

    private readonly Lock _gate = new();
    private readonly List<PreviewLine> _console = [];
    private readonly List<PreviewLine> _requests = [];
    private readonly List<PreviewBlockedBody> _blocked = [];
    private int _consoleDropped;
    private int _requestsDropped;

    /// <summary>The chat whose model opened the page; null before any page.</summary>
    public string? SessionId { get; private set; }

    /// <summary>The page's address on its file server.</summary>
    public Uri? Address { get; private set; }

    /// <summary>The page's origin, <c>http://127.0.0.1:PORT</c>: the one place it loads from without asking.</summary>
    public string? Origin { get; private set; }

    /// <summary>The key the file server wants on every request.</summary>
    public string? Key { get; private set; }

    /// <summary>Whether the pane shows the page: false before any page, and after the user closed it.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>What the header says: the page's title, or its file's path.</summary>
    [ObservableProperty]
    public partial string Heading { get; private set; } = string.Empty;

    /// <summary>One line under the header after the page tried to go somewhere else; null otherwise.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>The file's path in the folder, as the model gave it.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Whether the user closed the page since the model opened it.</summary>
    public bool ClosedByUser { get; private set; }

    /// <summary>The mockup board the pane shows (plan revision 177); null for a page.</summary>
    public PreviewBoard? Board { get; private set; }

    /// <summary>The board a mockup was opened at full size from, which the header offers the way back to; null otherwise.</summary>
    public PreviewBoard? ReturnTo { get; private set; }

    /// <summary>Whether the pane shows a mockup board.</summary>
    [ObservableProperty]
    public partial bool IsBoard { get; private set; }

    /// <summary>The board's zoom, as the header shows it: <c>100%</c>.</summary>
    [ObservableProperty]
    public partial string Zoom { get; private set; } = "100%";

    /// <summary>The selected mockup's file on the board; null when none is.</summary>
    [ObservableProperty]
    public partial string? Selected { get; private set; }

    /// <summary>Whether the header offers the way back to the board a mockup was opened from.</summary>
    [ObservableProperty]
    public partial bool CanGoBack { get; private set; }

    /// <summary>Raised when a frame's marks change: it logged a script error, or its file was refused.</summary>
    public event EventHandler? MarksChanged;

    /// <summary>
    /// A new page, for <paramref name="sessionId"/>'s chat: what was recorded of the last one is dropped. <paramref name="board"/> when the
    /// page is a mockup board; <paramref name="returnTo"/> when it is a mockup opened at full size from one.
    /// </summary>
    public void Begin(string sessionId, Uri address, string origin, string key, string name, PreviewBoard? board = null, PreviewBoard? returnTo = null)
    {
        lock (_gate)
        {
            (SessionId, Address, Origin, Key, Name) = (sessionId, address, origin, key, name);
            _console.Clear();
            _requests.Clear();
            _blocked.Clear();
            (_consoleDropped, _requestsDropped) = (0, 0);
        }

        (Board, ReturnTo) = (board, returnTo);
        ClosedByUser = false;
        Notice = null;
        Heading = board is null ? name : board.Heading;
        Selected = null;
        Zoom = "100%";
        IsBoard = board is not null;
        CanGoBack = returnTo is not null;
        IsOpen = true;
    }

    /// <summary>The board said where everything lies now: the header follows its zoom and selection.</summary>
    public void BoardSaid(BoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Board is not { } board)
        {
            return;
        }

        board.Said(state);
        Zoom = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(state.View.Zoom * 100)}%");
        Selected = state.Selected;
    }

    /// <summary>A new document of a board's frame started: its marks start again.</summary>
    public void FrameLoading(string file)
    {
        if (Board is { } board)
        {
            if (board.IsMockups)
            {
                // Drop the previous document's console when its replacement starts, before the new scripts run.
                _ = TakeConsole(file);
            }

            board.Loading(file);
            MarksChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The user closed the pane: the page is gone, and the model's next read is told so.</summary>
    public void Close()
    {
        ClosedByUser = IsOpen;
        IsOpen = false;
        Notice = null;
    }

    /// <summary>Whether <paramref name="address"/> is on the page's own file server.</summary>
    public bool Owns(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return Origin is { } origin && string.Equals(OriginOf(address), origin, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The origin of <paramref name="address"/>: its scheme, host and port.</summary>
    public static string OriginOf(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return string.Create(CultureInfo.InvariantCulture, $"{address.Scheme}://{address.Authority}");
    }

    /// <summary>The page's document title changed; a board keeps its own heading.</summary>
    public void Titled(string? title)
    {
        if (Board is null)
        {
            Heading = string.IsNullOrWhiteSpace(title) ? Name : title.Trim();
        }
    }

    /// <summary>The page logged a line, or threw; on a board, an error counts against the frame it came from.</summary>
    public void Logged(PreviewLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        lock (_gate)
        {
            _consoleDropped += Add(_console, line);
        }

        if (line is { Frame: { } frame, Kind: "error" or "assert" } && Board is { } board)
        {
            board.Failed(frame);
            MarksChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A request of the page was answered; on a board, a frame's own document that was refused is marked.</summary>
    public void Answered(string method, string address, int status)
    {
        if (Board is { } shown && Uri.TryCreate(address, UriKind.Absolute, out Uri? asked) && Owns(asked) && asked.AbsolutePath.StartsWith("/.ag1s/", StringComparison.Ordinal) && shown.MockupOf(address) is null)
        {
            // The board's own page, script, style and listing are the harness's requests, not the mockups'.
            return;
        }

        Request(new PreviewLine(string.Create(CultureInfo.InvariantCulture, $"{method} {status}"), address));
        if (Board is { } board && board.MockupOf(address) is { } file)
        {
            board.Answered(file, status);
            MarksChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A request of the page was refused before it was sent.</summary>
    public void Refused(PreviewBlockedBody blocked)
    {
        ArgumentNullException.ThrowIfNull(blocked);
        Request(new PreviewLine($"{blocked.Method} refused", blocked.Location, PreviewWords.Reason(blocked.Reason, blocked.Address)));
        lock (_gate)
        {
            if (_blocked.Count < PreviewAnswer.MaxBlocked)
            {
                _blocked.Add(blocked);
            }
        }
    }

    /// <summary>Says <paramref name="words"/> for the owner in the line under the header, until <see cref="Untell"/> or another page.</summary>
    public void Tell(string words) => Notice = words;

    /// <summary>Takes <paramref name="words"/> away from the line under the header, if it still says them.</summary>
    public void Untell(string words)
    {
        if (string.Equals(Notice, words, StringComparison.Ordinal))
        {
            Notice = null;
        }
    }

    /// <summary>The page tried to go to <paramref name="address"/>, another site: it stayed where it was, and says so in one line.</summary>
    public void NavigationRefused(string address)
    {
        string host = Uri.TryCreate(address, UriKind.Absolute, out Uri? parsed) && parsed.Host.Length > 0 ? parsed.Host : address;
        Notice = PreviewWords.NavigationRefused(host);
        Logged(new PreviewLine("preview", Notice + " Address: " + address));
        Refused(new PreviewBlockedBody("GET", address, PreviewReasons.NavigationAway));
    }

    /// <summary>The console since the last read, and how many older lines were dropped; empties it.</summary>
    public (IReadOnlyList<PreviewLine> Lines, int Dropped) TakeConsole()
    {
        lock (_gate)
        {
            (IReadOnlyList<PreviewLine> lines, int dropped) = ([.. _console], _consoleDropped);
            _console.Clear();
            _consoleDropped = 0;
            return (lines, dropped);
        }
    }

    /// <summary>The console lines of one frame of a board since the last read; takes those alone and leaves the others.</summary>
    public IReadOnlyList<PreviewLine> TakeConsole(string frame)
    {
        lock (_gate)
        {
            List<PreviewLine> lines = [.. _console.Where(line => string.Equals(line.Frame, frame, StringComparison.OrdinalIgnoreCase))];
            _ = _console.RemoveAll(line => string.Equals(line.Frame, frame, StringComparison.OrdinalIgnoreCase));
            return lines;
        }
    }

    /// <summary>The console since the last read, left in place, for an answer that only mentions it.</summary>
    public IReadOnlyList<PreviewLine> PeekConsole()
    {
        lock (_gate)
        {
            return [.. _console];
        }
    }

    /// <summary>The requests since the last read, and how many older ones were dropped; empties them.</summary>
    public (IReadOnlyList<PreviewLine> Lines, int Dropped) TakeRequests()
    {
        lock (_gate)
        {
            (IReadOnlyList<PreviewLine> lines, int dropped) = ([.. _requests], _requestsDropped);
            _requests.Clear();
            _requestsDropped = 0;
            return (lines, dropped);
        }
    }

    /// <summary>What was refused since the last answer, for the Host's journal; empties it.</summary>
    public IReadOnlyList<PreviewBlockedBody> TakeBlocked()
    {
        lock (_gate)
        {
            IReadOnlyList<PreviewBlockedBody> blocked = [.. _blocked];
            _blocked.Clear();
            return blocked;
        }
    }

    private void Request(PreviewLine line)
    {
        lock (_gate)
        {
            _requestsDropped += Add(_requests, line);
        }
    }

    private static int Add(List<PreviewLine> lines, PreviewLine line)
    {
        lines.Add(line);
        if (lines.Count <= MostLines)
        {
            return 0;
        }

        lines.RemoveAt(0);
        return 1;
    }
}
