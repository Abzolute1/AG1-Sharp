using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;

namespace Ag1.Host.Preview.Board;

/// <summary>
/// The folders of one workspace opened as mockup boards (design spec P9.0b, plan revision 177), for its file server. A folder is a
/// board only once it was opened as one, by the model's <c>open</c> or the owner's desktop, and only while it is a real folder of the
/// workspace (no link or junction): the board's addresses answer for no other. Its list is read through the workspace's handle, one level,
/// without following a link: each HTML or SVG file, its size and title from its head, and where its frame lies. A new file is given a
/// free place and kept at once, so it never moves; a file that went is forgotten. A watcher on the folder (no subfolders) only counts
/// changes; a board that has seen the latest count waits for the next, at most <see cref="Longest"/>, so nothing is asked again and again.
/// </summary>
internal sealed class BoardFolders : IDisposable
{
    /// <summary>The most folders of one workspace open as boards at once; the oldest closes first.</summary>
    public const int MostFolders = 8;

    /// <summary>The longest a board's request for a change waits before it is answered with the list as it is.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(25);

    private const int MostHeads = 512;

    private readonly WorkspaceHandle _workspace;
    private readonly Func<string, BoardLayoutBody?> _load;
    private readonly Action<string, BoardLayoutBody> _save;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly List<Watched> _open = [];
    private readonly Dictionary<(string File, string Stamp), MockupHead> _heads = [];
    private readonly Dictionary<string, BoardLayoutBody> _unkept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Boards of <paramref name="workspace"/>'s folders, whose layouts <paramref name="load"/> reads and <paramref name="save"/> keeps;
    /// without them, layouts live as long as the server.
    /// </summary>
    public BoardFolders(WorkspaceHandle workspace, Func<string, BoardLayoutBody?>? load, Action<string, BoardLayoutBody>? save, TimeProvider time)
    {
        _workspace = workspace;
        _load = load ?? (folder => _unkept.GetValueOrDefault(folder));
        _save = save ?? ((folder, layout) => _unkept[folder] = layout);
        _time = time;
    }

    /// <summary>Opens <paramref name="folder"/> as a board; false when it is no folder of the workspace, or is a link.</summary>
    public bool Open(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (Mockups(folder) is null)
        {
            return false;
        }

        Watched? closed = null;
        lock (_gate)
        {
            if (Find(folder) is { } open)
            {
                _open.Remove(open);
                _open.Add(open);
                return true;
            }

            if (_open.Count == MostFolders)
            {
                closed = _open[0];
                _open.RemoveAt(0);
            }

            var watched = new Watched(folder);
            _open.Add(watched);
            watched.Watch(_workspace);
        }

        closed?.Dispose();
        return true;
    }

    /// <summary>Whether <paramref name="folder"/> is open as a board.</summary>
    public bool IsOpen(string folder)
    {
        lock (_gate)
        {
            return Find(folder) is not null;
        }
    }

    /// <summary>How many mockups <paramref name="folder"/> holds now; 0 when none, or when it is no folder.</summary>
    public int Count(string folder) => Mockups(folder)?.Count ?? 0;

    /// <summary>
    /// Keeps <paramref name="layout"/> for <paramref name="folder"/>, an open board: a frame of a file the layout does not name but which
    /// has a place and is still there keeps it, since the board may not have seen it yet.
    /// </summary>
    /// <exception cref="Ag1Exception">The folder is not open as a board, or the layout is out of bounds.</exception>
    public void Save(string folder, BoardLayoutBody layout)
    {
        if (!IsOpen(folder))
        {
            throw new Ag1Exception(ErrorCodes.PreviewRefused, "That folder is not open as a board.");
        }

        if (BoardLayouts.Problem(layout) is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ToolArgumentsInvalid, problem);
        }

        lock (_gate)
        {
            IReadOnlyList<WorkspaceEntry> present = Mockups(folder) ?? [];
            var named = new HashSet<string>(layout.Frames.Select(static frame => frame.File), StringComparer.OrdinalIgnoreCase);
            BoardFrameBody[] unseen = [.. (_load(folder)?.Frames ?? []).Where(frame => !named.Contains(frame.File) && present.Any(file => file.Name.Equals(frame.File, StringComparison.OrdinalIgnoreCase)))];
            if (!Kept(folder, unseen.Length == 0 ? layout : layout with { Frames = [.. layout.Frames, .. unseen.Take(BoardLayouts.MostFrames - layout.Frames.Count)] }))
            {
                throw new Ag1Exception(ErrorCodes.PreviewFailed, "The board's layout could not be kept: its file could not be written.");
            }
        }
    }

    /// <summary>Keeps a layout; false when its file could not be written, and then the board keeps it until the next try.</summary>
    private bool Kept(string folder, BoardLayoutBody layout)
    {
        try
        {
            _save(folder, layout);
            return true;
        }
        catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The reply to a board's request for <paramref name="folder"/>'s list: at once, unless <paramref name="after"/> is the latest count of
    /// changes, and then once the folder changes, or after <see cref="Longest"/>.
    /// </summary>
    public FileReply List(string folder, long? after)
    {
        Watched? open;
        lock (_gate)
        {
            open = Find(folder);
        }

        if (open is null)
        {
            return FileReply.Status(404, "Not Found");
        }

        (long version, Task changed) = open.Now();
        if (after != version)
        {
            return Listed(folder, version);
        }

        return FileReply.Waiting(async gone =>
        {
            try
            {
                await changed.WaitAsync(Longest, _time, gone).ConfigureAwait(false);
            }
            catch (Exception waited) when (waited is TimeoutException or OperationCanceledException)
            {
                // Answered with the list as it is: the board asks again.
            }

            return Listed(folder, open.Now().Version);
        });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (Watched watched in _open)
            {
                watched.Dispose();
            }

            _open.Clear();
        }
    }

    /// <summary>The list as JSON: the folder, the count of changes, the view, and each mockup with its place, size, title and stamp.</summary>
    private FileReply Listed(string folder, long version)
    {
        IReadOnlyList<WorkspaceEntry>? files = Mockups(folder);
        if (files is null)
        {
            return FileReply.Status(404, "Not Found");
        }

        var frames = new List<(WorkspaceEntry File, MockupHead Head, BoardFrameBody Place)>();
        BoardViewBody? view;
        lock (_gate)
        {
            BoardLayoutBody kept = _load(folder) ?? new BoardLayoutBody([]);
            view = kept.View;
            var places = kept.Frames.ToDictionary(static frame => frame.File, StringComparer.OrdinalIgnoreCase);
            var arriving = new List<(WorkspaceEntry File, MockupHead Head)>();
            foreach (WorkspaceEntry file in files)
            {
                MockupHead head = Head(folder, file);
                if (places.TryGetValue(file.Name, out BoardFrameBody? place))
                {
                    frames.Add((file, head, place with { File = file.Name }));
                }
                else
                {
                    arriving.Add((file, head));
                }
            }

            // A new mockup gets a free place by itself, kept at once so that it never moves; a file that went is forgotten.
            IReadOnlyList<BoardBox> boxes = BoardPlacement.Place(
                [.. frames.Select(static frame => new BoardBox(frame.Place.X, frame.Place.Y, frame.Place.Width ?? frame.Head.Width, frame.Place.Height ?? frame.Head.Height))],
                [.. arriving.Select(static one => ((double)one.Head.Width, (double)one.Head.Height))]);
            frames.AddRange(arriving.Select((one, index) => (one.File, one.Head, new BoardFrameBody(one.File.Name, boxes[index].X, boxes[index].Y))));
            if (arriving.Count > 0 || frames.Count != kept.Frames.Count)
            {
                _ = Kept(folder, new BoardLayoutBody([.. frames.Select(static frame => frame.Place)], view));
            }
        }

        return FileReply.Json(Json(folder, version, view, frames));
    }

    private static byte[] Json(string folder, long version, BoardViewBody? view, List<(WorkspaceEntry File, MockupHead Head, BoardFrameBody Place)> frames)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("folder", folder);
            writer.WriteNumber("version", version);
            if (view is null)
            {
                writer.WriteNull("view");
            }
            else
            {
                writer.WriteStartObject("view");
                writer.WriteNumber("x", view.X);
                writer.WriteNumber("y", view.Y);
                writer.WriteNumber("zoom", view.Zoom);
                writer.WriteEndObject();
            }

            writer.WriteStartArray("frames");
            foreach ((WorkspaceEntry file, MockupHead head, BoardFrameBody place) in frames.OrderBy(static frame => frame.File.Name, StringComparer.OrdinalIgnoreCase))
            {
                writer.WriteStartObject();
                writer.WriteString("file", file.Name);
                writer.WriteString("title", head.Title);
                writer.WriteNumber("width", place.Width ?? head.Width);
                writer.WriteNumber("height", place.Height ?? head.Height);
                writer.WriteBoolean("sized", place.Width is not null);
                writer.WriteNumber("x", place.X);
                writer.WriteNumber("y", place.Y);
                writer.WriteString("stamp", Stamp(file));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Changes whenever the file is written or replaced: its identity, last write and length.</summary>
    private static string Stamp(WorkspaceEntry file) => string.Create(CultureInfo.InvariantCulture, $"{file.FileId:x}-{file.LastWriteTime:x}-{file.Length:x}");

    /// <summary>
    /// The mockups of <paramref name="folder"/>, by name, at most <see cref="BoardLayouts.MostFrames"/>: its HTML and SVG files, no link,
    /// no folder, nothing hidden; null when it is no folder of the workspace.
    /// </summary>
    private IReadOnlyList<WorkspaceEntry>? Mockups(string folder)
    {
        try
        {
            return [.. _workspace.List(folder)
                .Where(static entry => !entry.IsDirectory && !entry.IsReparsePoint && BoardLayouts.IsMockupName(entry.Name))
                .OrderBy(static entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Take(BoardLayouts.MostFrames)];
        }
        catch (Exception refused) when (refused is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The head of a mockup, read once for each version of the file.</summary>
    private MockupHead Head(string folder, WorkspaceEntry file)
    {
        (string, string) key = (file.Name, Stamp(file));
        if (_heads.TryGetValue(key, out MockupHead? known))
        {
            return known;
        }

        MockupHead head;
        try
        {
            using FileStream stream = _workspace.OpenRead(folder + "/" + file.Name);
            byte[] start = new byte[MockupHead.MostBytes];
            int read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            head = MockupHead.Of(start.AsSpan(0, read), file.Name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception refused) when (refused is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            head = MockupHead.Default;
        }

        if (_heads.Count >= MostHeads)
        {
            _heads.Clear();
        }

        _heads[key] = head;
        return head;
    }

    private Watched? Find(string folder) => _open.FirstOrDefault(open => open.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>One folder open as a board: its count of changes, what waits for the next, and the watcher that counts them.</summary>
    private sealed class Watched(string folder) : IDisposable
    {
        private readonly Lock _gate = new();
        private long _version = 1;
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private FileSystemWatcher? _watcher;

        public string Folder { get; } = folder;

        /// <summary>The count now, and what completes at the next change.</summary>
        public (long Version, Task Changed) Now()
        {
            lock (_gate)
            {
                return (_version, _changed.Task);
            }
        }

        /// <summary>Watches the folder, found through the workspace's handle; a folder that cannot be watched is listed only when asked.</summary>
        public void Watch(WorkspaceHandle workspace)
        {
            try
            {
                var watcher = new FileSystemWatcher(workspace.DirectoryPath(Folder))
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Created += (_, _) => Bump();
                watcher.Changed += (_, _) => Bump();
                watcher.Deleted += (_, _) => Bump();
                watcher.Renamed += (_, _) => Bump();
                watcher.Error += (_, _) => Bump();
                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
            }
            catch (Exception unwatched) when (unwatched is WorkspacePathException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Listed when the board asks, every Longest at most.
            }
        }

        public void Dispose()
        {
            _watcher?.Dispose();
            Bump();
        }

        private void Bump()
        {
            TaskCompletionSource changed;
            lock (_gate)
            {
                _version++;
                changed = _changed;
                _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            changed.TrySetResult();
        }
    }
}
