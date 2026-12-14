using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Preview.Board;

namespace Ag1.Host.Preview.Mockups;

/// <summary>
/// The session boards one file server answers (the mockup tool, 2026-12-10): the mockups of each session of its workspace that showed one
/// or whose board the owner opened, on the board page a folder's mockups use, with the same placement. A session's board is answered only
/// once opened here, so the server of one workspace never serves the mockups of another's sessions. Its list has the shape of a folder's,
/// a frame for each mockup at its latest version (its file the mockup's name with <c>.html</c>, its stamp the version), with how many
/// versions it has and whether its height is measured; a board that has seen the latest count of saves waits for the next.
/// </summary>
internal sealed class SessionBoards(MockupStore store, TimeProvider time)
{
    /// <summary>The most sessions one server answers at once; the oldest is forgotten first.</summary>
    public const int MostSessions = 32;

    /// <summary>
    /// What a mockup may reach: nothing but itself. Its own inline styles and scripts, and data and blob addresses; no file of the workspace,
    /// no site, no fetch, socket, frame, plugin or form, so that a mockup is the self-contained page the tool asks for and stands alone
    /// when saved.
    /// </summary>
    public const string Policy =
        "default-src 'unsafe-inline' 'unsafe-eval' data: blob:; connect-src 'none'; frame-src 'none'; worker-src blob:; object-src 'none'; "
        + "base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    private readonly Lock _gate = new();
    private readonly List<SessionId> _open = [];

    /// <summary>The store the mockups are read from.</summary>
    public MockupStore Store => store;

    /// <summary>Lets this server answer <paramref name="session"/>'s board.</summary>
    public void Open(SessionId session)
    {
        lock (_gate)
        {
            _ = _open.Remove(session);
            _open.Add(session);
            if (_open.Count > MostSessions)
            {
                _open.RemoveAt(0);
            }
        }
    }

    /// <summary>Whether this server answers <paramref name="session"/>'s board.</summary>
    public bool IsOpen(SessionId session)
    {
        lock (_gate)
        {
            return _open.Contains(session);
        }
    }

    /// <summary>The reply to the board's request for its list: at once, unless it has seen the latest saves, and then at the next.</summary>
    public FileReply List(SessionId session, long? after)
    {
        if (!IsOpen(session))
        {
            return FileReply.Status(404, "Not Found");
        }

        (long version, Task changed) = store.Now(session);
        if (after != version)
        {
            return Listed(session, version);
        }

        return FileReply.Waiting(async gone =>
        {
            try
            {
                await changed.WaitAsync(BoardFolders.Longest, time, gone).ConfigureAwait(false);
            }
            catch (Exception waited) when (waited is TimeoutException or OperationCanceledException)
            {
                // Answered with the list as it is: the board asks again.
            }

            return Listed(session, store.Now(session).Version);
        });
    }

    /// <summary>A version of a mockup of an open session's board, as its whole document; 404 for anything else.</summary>
    public FileReply Document(SessionId session, string name, int? version, bool headOnly)
    {
        if (!IsOpen(session) || store.Document(session, name, version) is not { } found)
        {
            return FileReply.Status(404, "Not Found");
        }

        FileReply reply = FileReply.Bytes(Encoding.UTF8.GetBytes(found.Document), found.Version.Kind == MockupKind.Svg ? "image/svg+xml" : "text/html; charset=utf-8", Policy);
        return headOnly ? reply.AsHead() : reply;
    }

    /// <summary>Keeps the layout the owner left the session's board in; a frame not named that still has a place keeps it.</summary>
    /// <exception cref="Domain.Errors.Ag1Exception">The board is not open here, or the layout is out of bounds.</exception>
    public void Save(SessionId session, BoardLayoutBody layout)
    {
        if (!IsOpen(session))
        {
            throw new Domain.Errors.Ag1Exception(Domain.Errors.ErrorCodes.PreviewRefused, "That chat's mockups are not open as a board.");
        }

        if (BoardLayouts.Problem(layout) is { } problem)
        {
            throw new Domain.Errors.Ag1Exception(Domain.Errors.ErrorCodes.ToolArgumentsInvalid, problem);
        }

        lock (_gate)
        {
            var present = new HashSet<string>(store.List(session).Select(static mockup => BoardLayouts.MockupFileOf(mockup.Name)), StringComparer.Ordinal);
            var named = new HashSet<string>(layout.Frames.Select(static frame => frame.File), StringComparer.OrdinalIgnoreCase);
            BoardFrameBody[] unseen = [.. (store.Layout(session)?.Frames ?? []).Where(frame => !named.Contains(frame.File) && present.Contains(frame.File))];
            store.Keep(session, unseen.Length == 0 ? layout : layout with { Frames = [.. layout.Frames, .. unseen.Take(BoardLayouts.MostFrames - layout.Frames.Count)] });
        }
    }

    /// <summary>The list as JSON: a folder's list, with each frame's count of versions and whether its height is measured.</summary>
    private FileReply Listed(SessionId session, long version)
    {
        IReadOnlyList<MockupVersion> mockups = store.List(session);
        var frames = new List<(MockupVersion Mockup, BoardFrameBody Place)>();
        BoardViewBody? view;
        lock (_gate)
        {
            BoardLayoutBody kept = store.Layout(session) ?? new BoardLayoutBody([]);
            view = kept.View;
            var places = kept.Frames.ToDictionary(static frame => frame.File, StringComparer.OrdinalIgnoreCase);
            var arriving = new List<MockupVersion>();
            foreach (MockupVersion mockup in mockups.Take(BoardLayouts.MostFrames))
            {
                if (places.TryGetValue(BoardLayouts.MockupFileOf(mockup.Name), out BoardFrameBody? place))
                {
                    frames.Add((mockup, place));
                }
                else
                {
                    arriving.Add(mockup);
                }
            }

            // A new mockup gets a free place by itself, kept at once so that it never moves.
            IReadOnlyList<BoardBox> boxes = BoardPlacement.Place(
                [.. frames.Select(static frame => new BoardBox(frame.Place.X, frame.Place.Y, frame.Place.Width ?? frame.Mockup.Width, frame.Place.Height ?? frame.Mockup.Height))],
                [.. arriving.Select(static mockup => ((double)mockup.Width, (double)mockup.Height))]);
            frames.AddRange(arriving.Select((mockup, index) => (mockup, new BoardFrameBody(BoardLayouts.MockupFileOf(mockup.Name), boxes[index].X, boxes[index].Y))));
            if (arriving.Count > 0)
            {
                try
                {
                    store.Keep(session, new BoardLayoutBody([.. frames.Select(static frame => frame.Place)], view));
                }
                catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException)
                {
                    // Placed again at the next list, where the same free place is found.
                }
            }
        }

        return FileReply.Json(Json(session, version, view, frames));
    }

    private static byte[] Json(SessionId session, long version, BoardViewBody? view, List<(MockupVersion Mockup, BoardFrameBody Place)> frames)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("folder", BoardLayouts.MockupsFolderOf(session));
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
            foreach ((MockupVersion mockup, BoardFrameBody place) in frames.OrderBy(static frame => frame.Mockup.Name, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("file", BoardLayouts.MockupFileOf(mockup.Name));
                writer.WriteString("title", mockup.Title);
                writer.WriteNumber("width", place.Width ?? mockup.Width);
                writer.WriteNumber("height", place.Height ?? mockup.Height);
                writer.WriteBoolean("sized", place.Width is not null);
                writer.WriteNumber("x", place.X);
                writer.WriteNumber("y", place.Y);
                writer.WriteString("stamp", mockup.Version.ToString(CultureInfo.InvariantCulture));
                writer.WriteNumber("versions", mockup.Versions);

                // Each version's title, so a label names the version the owner steps back to; empty where it is not known.
                writer.WriteStartArray("titles");
                foreach (string title in MockupStore.TitlesOf(mockup))
                {
                    writer.WriteStringValue(title);
                }

                writer.WriteEndArray();
                writer.WriteBoolean("measured", mockup.Measured && place.Width is null);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}
