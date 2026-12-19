using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Host.Preview.Board;
using Ag1.Security.Windows.Paths;

namespace Ag1.Host.Preview;

/// <summary>
/// A session's folder served read-only to its preview (design spec P9.0, plan revision 167): on 127.0.0.1 alone, at a port Windows
/// picks, GET and HEAD only, each file resolved through the workspace's own handle one component at a time without following a link,
/// exactly as the tools read files, so no path (<c>..</c>, a drive, UNC, a stream, a device name, a link or junction) leads outside the
/// folder. No folder is ever listed; <c>.git</c> and <c>.ag1s</c> are not served. Every request must carry the server's key in a header,
/// which the desktop adds to its pane's requests and nothing else on this computer knows, and must name this server as its host. The
/// addresses under <c>/.ag1s/</c>, which no file of the folder can take since <c>.ag1s</c> is never served, are the harness's own: the
/// mockup board's page, script and style, and the listing of a folder opened as a board (P9.0b, plan revision 177), answered before any
/// file is looked for, and only for a folder opened as a board.
/// </summary>
internal sealed class WorkspaceFileServer : IAsyncDisposable
{
    /// <summary>The header every request carries the key in.</summary>
    public const string KeyHeader = Contracts.Ipc.PreviewMethods.KeyHeader;

    /// <summary>The largest file served.</summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    private const int MaxHeadBytes = 16 * 1024;
    private const int MaxConnections = 16;

    /// <summary>
    /// What a page may reach besides its own files, which the desktop also judges request by request: scripts, styles, pictures, fonts and
    /// media over https from the sites the user allows; its own fetches, sockets and frames only to this server, since a socket is not a
    /// request the desktop sees and a frame of another site is a page with rules of its own; no plugin, no form sent elsewhere.
    /// </summary>
    private const string Policy =
        "default-src 'self' 'unsafe-inline' 'unsafe-eval' data: blob: https:; connect-src 'self' data: blob:; frame-src 'self'; worker-src 'self' blob:; "
        + "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    private static readonly TimeSpan HeadTime = TimeSpan.FromSeconds(10);

    private readonly WorkspaceHandle _workspace;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task _accepting;

    private WorkspaceFileServer(WorkspaceHandle workspace, Func<string, BoardLayoutBody?>? load, Action<string, BoardLayoutBody>? save, TimeProvider time, Mockups.MockupStore? mockups)
    {
        _workspace = workspace;
        Boards = new BoardFolders(workspace, load, save, time);
        Sessions = mockups is null ? null : new Mockups.SessionBoards(mockups, time);
        _listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        // A fixed number of workers, each taking one connection at a time: no more are served at once, and none is left behind on stopping.
        _accepting = Task.WhenAll(Enumerable.Range(0, MaxConnections).Select(_ => Task.Run(AcceptAsync)));
    }

    /// <summary>The port it listens on, on 127.0.0.1.</summary>
    public int Port { get; }

    /// <summary>The origin pages are served from: <c>http://127.0.0.1:PORT</c>.</summary>
    public string Origin => string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{Port}");

    /// <summary>The address it is bound to, for the tests that prove it is loopback alone.</summary>
    public IPEndPoint Bound => (IPEndPoint)_listener.LocalEndpoint;

    /// <summary>The key every request must carry in <see cref="KeyHeader"/>.</summary>
    public string Key { get; }

    /// <summary>The folders of the workspace opened as mockup boards (plan revision 177), answered under <c>/.ag1s/</c>.</summary>
    public BoardFolders Boards { get; }

    /// <summary>
    /// The boards of the mockup tool's mockups (2026-12-10) of this workspace's sessions that showed one, answered under
    /// <c>/.ag1s/mockups/</c>; null for a server without a store of mockups.
    /// </summary>
    public Mockups.SessionBoards? Sessions { get; }

    /// <summary>
    /// Starts serving the folder <paramref name="workspace"/> is open on; the server owns the handle from now on. A board's layout is read
    /// with <paramref name="load"/> and kept with <paramref name="save"/>, by folder; without them it lives as long as the server. The
    /// sessions' mockups are read from <paramref name="mockups"/>; without it the server answers no session's board.
    /// </summary>
    public static WorkspaceFileServer Start(WorkspaceHandle workspace, Func<string, BoardLayoutBody?>? load = null, Action<string, BoardLayoutBody>? save = null, TimeProvider? time = null, Mockups.MockupStore? mockups = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return new WorkspaceFileServer(workspace, load, save, time ?? TimeProvider.System, mockups);
    }

    /// <summary>Stops listening, ends the connections and closes the folder's handle.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        _listener.Dispose();
        Boards.Dispose();
        try
        {
            await _accepting.ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Stopped.
        }

        _workspace.Dispose();
        _stopping.Dispose();
    }

    /// <summary>The address of <paramref name="folder"/>'s board on this server.</summary>
    public string BoardOf(string folder) => Origin + BoardAddress.PageOf(folder);

    /// <summary>The address of <paramref name="session"/>'s board of mockups on this server (2026-12-10).</summary>
    public string MockupsOf(Domain.Ids.SessionId session) => Origin + BoardAddress.MockupsOf(session);

    /// <summary>Whether the folder has the folder <paramref name="path"/>, as a board would find it: a real folder, not a link.</summary>
    public bool HasFolder(string path)
    {
        try
        {
            _ = _workspace.List(path);
            return true;
        }
        catch (Exception refused) when (refused is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task AcceptAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stopping.Token).ConfigureAwait(false);
            }
            catch (Exception stopped) when (_stopping.IsCancellationRequested && stopped is InvalidOperationException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The server stopped, perhaps before this worker first asked for a connection: a stopped listener says it is not listening.
                return;
            }

            using (client)
            {
                await ServeAsync(client).ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (var time = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token))
            {
                time.CancelAfter(HeadTime);
                NetworkStream stream = client.GetStream();
                string? head = await ReadHeadAsync(stream, time.Token).ConfigureAwait(false);
                FileReply reply = head is null ? FileReply.Status(400, "Bad Request") : Answer(head);
                time.CancelAfter(Timeout.InfiniteTimeSpan);
                if (reply.Later is { } later)
                {
                    reply = await LaterAsync(stream, later).ConfigureAwait(false);
                }

                await reply.WriteAsync(stream, Policy, _stopping.Token).ConfigureAwait(false);
            }
        }
        catch (Exception gone) when (gone is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The browser went away, or the server stopped.
        }
    }

    /// <summary>
    /// Waits for a reply that comes later, until the server stops or the browser goes away: a browser sends nothing after its request's
    /// head, so a read that ends says it closed the connection.
    /// </summary>
    private async Task<FileReply> LaterAsync(NetworkStream stream, Func<CancellationToken, Task<FileReply>> later)
    {
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        Task watching = WatchAsync();
        try
        {
            return await later(gone.Token).ConfigureAwait(false);
        }
        finally
        {
            await gone.CancelAsync().ConfigureAwait(false);
            await watching.ConfigureAwait(false);
        }

        async Task WatchAsync()
        {
            try
            {
                _ = await stream.ReadAsync(new byte[1], gone.Token).ConfigureAwait(false);
            }
            catch (Exception ended) when (ended is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The wait ended, one way or the other.
            }

            await gone.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Whether the folder has the file <paramref name="path"/> (components joined by <c>/</c>), as a request would find it.</summary>
    public bool Has(string path)
    {
        try
        {
            _workspace.OpenRead(path).Dispose();
            return true;
        }
        catch (Exception refused) when (refused is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The reply to one request head; internal for the tests that send every escape.</summary>
    internal FileReply Answer(string head)
    {
        string[] lines = head.Split("\r\n");
        string[] request = lines[0].Split(' ');
        if (request.Length != 3 || !request[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return FileReply.Status(400, "Bad Request");
        }

        if (request[0] is not ("GET" or "HEAD"))
        {
            return FileReply.Status(405, "Method Not Allowed");
        }

        (string? host, string? key, bool twice, bool optionalIcon) = Headers(lines);
        if (twice || !string.Equals(host, $"127.0.0.1:{Port.ToString(CultureInfo.InvariantCulture)}", StringComparison.OrdinalIgnoreCase)
            || key is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(key), Encoding.ASCII.GetBytes(Key)))
        {
            return FileReply.Status(403, "Forbidden");
        }

        bool headOnly = string.Equals(request[0], "HEAD", StringComparison.Ordinal);

        // The harness's own addresses come first and never reach the folder: no file of it can stand in for the board.
        if (BoardAddress.Of(request[1]) is { } reserved)
        {
            FileReply own = Reserved(reserved, headOnly);
            return headOnly ? own.AsHead() : own;
        }

        FileReply reply = FilePaths.Resolve(request[1]) is { } path ? Open(path, headOnly) : FileReply.Status(404, "Not Found");
        // Always serve a real favicon. Only the browser's unsolicited fallback is optional.
        return optionalIcon && !headOnly && request[1] is "/favicon.ico" && reply.Code == 404
            ? FileReply.Status(204, "No Content")
            : reply;
    }

    /// <summary>
    /// The board's page, script, style, icon or list; a folder not opened as a board has none. A session's board of mockups, its list and
    /// each mockup's document are answered only for a session whose board was opened on this server (2026-12-10).
    /// </summary>
    private FileReply Reserved(BoardAddress address, bool headOnly) => address.Route switch
    {
        BoardRoute.Script or BoardRoute.Style or BoardRoute.Icon => BoardPage.Answer(address.Route),
        BoardRoute.Page when Boards.IsOpen(address.Folder!) => BoardPage.Answer(address.Route),
        BoardRoute.List => Boards.List(address.Folder!, address.After),
        BoardRoute.Text => Text(address.Folder!),
        BoardRoute.MockupPage when Sessions is { } sessions && sessions.IsOpen(address.Session!.Value) => BoardPage.Answer(BoardRoute.Page),
        BoardRoute.MockupList when Sessions is { } sessions => sessions.List(address.Session!.Value, address.After),
        BoardRoute.MockupDocument when Sessions is { } sessions => sessions.Document(address.Session!.Value, address.Mockup!, address.Version, headOnly),
        _ => FileReply.Status(404, "Not Found"),
    };

    /// <summary>The address of <paramref name="path"/> shown read-only as text on this server (row D-P8-118).</summary>
    public string TextOf(string path) => Origin + BoardAddress.TextOf(path);

    /// <summary>A file of the folder as a page of numbered lines (row D-P8-118), read through its handle as any file is.</summary>
    private FileReply Text(string path)
    {
        try
        {
            using FileStream file = _workspace.OpenRead(path);
            byte[]? bytes = null;
            if (file.Length <= TextView.MaxBytes)
            {
                bytes = new byte[file.Length];
                file.ReadExactly(bytes);
            }

            return FileReply.Bytes(TextView.Page(path, bytes), "text/html; charset=utf-8", TextView.Policy);
        }
        catch (Exception refused) when (refused is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return FileReply.Status(404, "Not Found");
        }
    }

    /// <summary>A file of the folder, through its handle; a folder is answered with its own address ending in a slash, never listed.</summary>
    private FileReply Open(string path, bool headOnly)
    {
        try
        {
            FileStream file = _workspace.OpenRead(path);
            if (file.Length > MaxFileBytes)
            {
                file.Dispose();
                return FileReply.Status(413, "Content Too Large");
            }

            return FileReply.Of(file, FileTypes.Of(path), headOnly);
        }
        catch (WorkspacePathException wrong) when (wrong.Code == ErrorCodes.PathWrongKind)
        {
            return FileReply.Moved("/" + string.Join('/', WorkspacePath.Parse(path).Components.Select(Uri.EscapeDataString)) + "/");
        }
        catch (Exception refused) when (refused is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return FileReply.Status(404, "Not Found");
        }
    }

    private static (string? Host, string? Key, bool Twice, bool OptionalIcon) Headers(string[] lines)
    {
        string? host = null;
        string? key = null;
        bool twice = false;
        bool optionalIcon = false;
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            string name = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
            {
                twice |= host is not null;
                host = value;
            }
            else if (string.Equals(name, KeyHeader, StringComparison.OrdinalIgnoreCase))
            {
                twice |= key is not null;
                key = value;
            }
            else if (string.Equals(name, PreviewMethods.DefaultIconHeader, StringComparison.OrdinalIgnoreCase))
            {
                optionalIcon = value is "1";
            }
        }

        return (host, key, twice, optionalIcon);
    }

    /// <summary>The request's head, up to the empty line; null when it is longer than 16 KiB or the connection ends first.</summary>
    private static async Task<string?> ReadHeadAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[MaxHeadBytes];
        int read = 0;
        while (read < buffer.Length)
        {
            int got = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (got == 0)
            {
                return null;
            }

            read += got;
            int end = buffer.AsSpan(0, read).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                return Encoding.Latin1.GetString(buffer, 0, end);
            }
        }

        return null;
    }
}
