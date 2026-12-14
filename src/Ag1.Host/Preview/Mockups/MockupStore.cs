using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using Ag1.Host.Preview.Board;

namespace Ag1.Host.Preview.Mockups;

/// <summary>
/// The mockups of each session (the mockup tool, 2026-12-10), kept in the data directory beside the session's other files, under
/// <c>sessions/SESSION/mockups</c>, never in its workspace: one folder for each name, holding every version as the model wrote it
/// (<c>N.html</c>) and what the Host made of it (<c>N.json</c>: its kind, title and size), and the layout of the session's board
/// (<c>board.json</c>). Each file is written whole beside its place and moved there, so a version is never half kept. At most
/// <see cref="MockupLimits.MostVersions"/> versions of a name and <see cref="MockupLimits.MostNames"/> names; a call past either is refused
/// in words the model can act on. Every save is counted, so the session's board hears of it at once.
/// </summary>
internal sealed class MockupStore
{
    /// <summary>The folder of a session's mockups, in its folder of the data directory.</summary>
    public const string FolderName = "mockups";

    /// <summary>The width of a fragment that gave none: what a pane of 760 pixels or more shows at 100%, its margins included.</summary>
    public const int FragmentWidth = 720;

    /// <summary>The height a fragment is first drawn at, before its content is measured.</summary>
    public const int FragmentHeight = 600;

    private const string LayoutFile = "board.json";
    private const string NamePrefix = "m-";
    private const int MostLayoutBytes = 256 * 1024;

    private readonly string _sessions;
    private readonly Lock _gate = new();
    private readonly Dictionary<SessionId, Signal> _signals = [];

    /// <summary>The mockups kept under <paramref name="dataDirectory"/>.</summary>
    public MockupStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _sessions = Path.Combine(dataDirectory, "sessions");
    }

    /// <summary>
    /// Keeps <paramref name="order"/> as the next version of its name: the first for a new name. Its size is the one asked for, else the
    /// one its head declares, else, for a fragment, <see cref="FragmentWidth"/> and a height measured once it is drawn.
    /// </summary>
    /// <exception cref="ToolException">A name or size out of bounds, a mockup too large, or one past the session's bounds.</exception>
    public MockupVersion Save(SessionId session, MockupOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (!MockupLimits.IsName(order.Name))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A mockup's name is 1 to 40 characters of a-z, 0-9 and -, such as home or pricing-b.");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(order.Html);
        if (bytes.Length > MockupLimits.MostBytes)
        {
            throw new ToolException(ErrorCodes.PreviewRefused, string.Create(CultureInfo.InvariantCulture, $"A mockup is at most 1 MiB and this one is {bytes.Length / 1024} KiB, so it was not shown. Draw it with less, or split it into several mockups."));
        }

        if (order.Width is { } asked && !MockupLimits.IsSide(asked) || order.Height is { } high && !MockupLimits.IsSide(high))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A mockup's width and height are 120 to 8000 CSS pixels; leave height out to fit a fragment's content.");
        }

        MockupKind kind = MockupDocument.KindOf(order.Html);
        ReadOnlySpan<byte> start = bytes.AsSpan(0, Math.Min(bytes.Length, MockupHead.MostBytes));
        MockupHead head = MockupHead.Of(start, kind == MockupKind.Svg);
        string title = Plain(order.Title) is { Length: > 0 } given ? given : head.Title.Length > 0 ? head.Title : order.Name;
        bool fragment = kind == MockupKind.Fragment && !MockupHead.Declares(start);
        int width = order.Width ?? (fragment ? FragmentWidth : head.Width);
        int height = order.Height ?? (fragment ? FragmentHeight : head.Height);
        bool measured = fragment && order.Height is null;

        lock (_gate)
        {
            string folder = FolderOf(session);
            string named = Path.Combine(folder, NamePrefix + order.Name);
            int versions = Versions(named);
            if (versions == 0 && Names(folder).Count >= MockupLimits.MostNames)
            {
                throw new ToolException(ErrorCodes.PreviewRefused, string.Create(CultureInfo.InvariantCulture, $"This chat already keeps {MockupLimits.MostNames} mockups, the most it keeps, so {order.Name} was not shown. Revise one of them by calling mockup with its name."));
            }

            if (versions >= MockupLimits.MostVersions)
            {
                throw new ToolException(ErrorCodes.PreviewRefused, string.Create(CultureInfo.InvariantCulture, $"The mockup {order.Name} already has {MockupLimits.MostVersions} versions, the most one keeps, so this one was not shown. Show it under a new name, such as {Suggested(order.Name)}."));
            }

            int version = versions + 1;
            // The newest version carries every version's title, so the board names the one the owner steps back to with one read.
            IReadOnlyList<string> before = Meta(order.Name, named, versions) is { } last ? TitlesOf(last) : [.. Enumerable.Repeat(string.Empty, versions)];
            var kept = new MockupVersion(order.Name, version, title, width, height, measured, kind) { Titles = [.. before, title] };
            _ = Directory.CreateDirectory(named);
            Write(Path.Combine(named, Number(version) + ".html"), bytes);
            Write(Path.Combine(named, Number(version) + ".json"), Meta(kept));
            Bump(session);
            return kept;
        }
    }

    /// <summary>The session's mockups, by name: each at its latest version.</summary>
    public IReadOnlyList<MockupVersion> List(SessionId session)
    {
        lock (_gate)
        {
            string folder = FolderOf(session);
            return [.. Names(folder)
                .Select(name => Meta(name, Path.Combine(folder, NamePrefix + name), null))
                .OfType<MockupVersion>()
                .OrderBy(static mockup => mockup.Name, StringComparer.Ordinal)];
        }
    }

    /// <summary>One version of a mockup, or its latest for null; null when the session has no such mockup or version.</summary>
    public MockupVersion? Find(SessionId session, string name, int? version)
    {
        if (!MockupLimits.IsName(name))
        {
            return null;
        }

        lock (_gate)
        {
            return Meta(name, Path.Combine(FolderOf(session), NamePrefix + name), version);
        }
    }

    /// <summary>The document a version is served as, whole and self-contained; null when there is no such version.</summary>
    public (MockupVersion Version, string Document)? Document(SessionId session, string name, int? version)
    {
        if (Find(session, name, version) is not { } found)
        {
            return null;
        }

        try
        {
            string html = File.ReadAllText(Path.Combine(FolderOf(session), NamePrefix + name, Number(found.Version) + ".html"), Encoding.UTF8);
            return (found, MockupDocument.Of(html, found.Kind, found.Title));
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The layout kept for the session's board; null when none is, or it cannot be read.</summary>
    public BoardLayoutBody? Layout(SessionId session)
    {
        string path = Path.Combine(FolderOf(session), LayoutFile);
        lock (_gate)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > MostLayoutBytes)
                {
                    return null;
                }

                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
                BoardLayoutBody layout = IpcBody.Decode<BoardLayoutBody>(document.RootElement);
                return BoardLayouts.Problem(layout) is null ? layout : null;
            }
            catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or JsonException or FrameProtocolException)
            {
                return null;
            }
        }
    }

    /// <summary>Keeps <paramref name="layout"/> for the session's board.</summary>
    /// <exception cref="ArgumentException">The layout is out of bounds.</exception>
    public void Keep(SessionId session, BoardLayoutBody layout)
    {
        if (BoardLayouts.Problem(layout) is { } problem)
        {
            throw new ArgumentException(problem, nameof(layout));
        }

        lock (_gate)
        {
            string folder = FolderOf(session);
            _ = Directory.CreateDirectory(folder);
            Write(Path.Combine(folder, LayoutFile), Encoding.UTF8.GetBytes(IpcBody.Encode(layout).GetRawText()));
        }
    }

    /// <summary>The count of the session's saves, and what completes at the next.</summary>
    public (long Version, Task Changed) Now(SessionId session)
    {
        lock (_gate)
        {
            Signal signal = SignalOf(session);
            return (signal.Count, signal.Next.Task);
        }
    }

    private string FolderOf(SessionId session) => Path.Combine(_sessions, session.ToString(), FolderName);

    private Signal SignalOf(SessionId session)
    {
        if (!_signals.TryGetValue(session, out Signal? signal))
        {
            signal = new Signal();
            _signals[session] = signal;
        }

        return signal;
    }

    private void Bump(SessionId session)
    {
        Signal signal = SignalOf(session);
        TaskCompletionSource next = signal.Next;
        signal.Count++;
        signal.Next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        next.TrySetResult();
    }

    /// <summary>The names kept in <paramref name="folder"/>, each a folder of its own.</summary>
    private static List<string> Names(string folder)
    {
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateDirectories(NamePrefix + "*")
                .Select(static directory => directory.Name[NamePrefix.Length..])
                .Where(MockupLimits.IsName)];
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>How many versions a name's folder holds: its highest number, since none is ever taken away.</summary>
    private static int Versions(string named)
    {
        try
        {
            return new DirectoryInfo(named).EnumerateFiles("*.json")
                .Select(static file => int.TryParse(Path.GetFileNameWithoutExtension(file.Name), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0)
                .DefaultIfEmpty(0)
                .Max();
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>What the Host made of a version, read from its file, with the count of versions; null when it is not there.</summary>
    private static MockupVersion? Meta(string name, string named, int? version)
    {
        int versions = Versions(named);
        int number = version ?? versions;
        if (number < 1 || number > versions)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(named, Number(number) + ".json")));
            JsonElement root = document.RootElement;
            MockupKind kind = Enum.TryParse(root.GetProperty("kind").GetString(), ignoreCase: true, out MockupKind read) ? read : MockupKind.Fragment;
            return new MockupVersion(name, number, root.GetProperty("title").GetString() ?? name, root.GetProperty("width").GetInt32(), root.GetProperty("height").GetInt32(), root.GetProperty("measured").GetBoolean(), kind)
            {
                Versions = versions,
                Titles = root.TryGetProperty("titles", out JsonElement titles) && titles.ValueKind == JsonValueKind.Array && titles.GetArrayLength() == number
                    ? [.. titles.EnumerateArray().Select(static one => one.ValueKind == JsonValueKind.String ? one.GetString() ?? string.Empty : string.Empty)]
                    : [],
            };
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static byte[] Meta(MockupVersion kept)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", kept.Kind.ToString().ToLowerInvariant());
            writer.WriteString("title", kept.Title);
            writer.WriteNumber("width", kept.Width);
            writer.WriteNumber("height", kept.Height);
            writer.WriteBoolean("measured", kept.Measured);
            writer.WriteStartArray("titles");
            foreach (string title in kept.Titles)
            {
                writer.WriteStringValue(title);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Every version's title up to <paramref name="kept"/>, first to last; an empty one for a version whose title is not known, as one saved
    /// before titles were kept together.
    /// </summary>
    internal static IReadOnlyList<string> TitlesOf(MockupVersion kept) =>
        kept.Titles.Count == kept.Version ? kept.Titles : [.. Enumerable.Repeat(string.Empty, kept.Version - 1), kept.Title];

    private static void Write(string path, byte[] bytes)
    {
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    private static string Number(int version) => version.ToString(CultureInfo.InvariantCulture);

    /// <summary>A title as one line of plain text, at most <see cref="MockupLimits.LongestTitle"/> characters; null for none.</summary>
    private static string? Plain(string? title)
    {
        if (title is null)
        {
            return null;
        }

        string text = new([.. string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Where(static c => !char.IsControl(c))]);
        return text.Length <= MockupLimits.LongestTitle ? text : text[..MockupLimits.LongestTitle];
    }

    /// <summary>A free name to suggest in place of one that has all its versions: the name with <c>-2</c>, within the longest name.</summary>
    private static string Suggested(string name) => (name.Length > MockupLimits.LongestName - 2 ? name[..(MockupLimits.LongestName - 2)] : name) + "-2";

    /// <summary>The count of a session's saves, and what waits for the next.</summary>
    private sealed class Signal
    {
        public long Count { get; set; } = 1;

        public TaskCompletionSource Next { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
