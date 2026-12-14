using System.Text.Json;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// What the preview's strip keeps that the chat's own record does not (2026-12-13): for each chat, the tabs the owner closed, each with the
/// stamp of the open it closed so that a later open brings it back, and the titles its pages said, so that the strip reads the same after a
/// restart. Kept by the desktop in <c>desktop\preview-tabs.json</c> under the data directory; a file that cannot be read keeps nothing, and
/// nothing in it reaches the Host. Small: <see cref="MostChats"/> chats, <see cref="MostEach"/> of each.
/// </summary>
public sealed class PreviewTabMemory
{
    /// <summary>The most chats kept; the one changed longest ago goes first.</summary>
    public const int MostChats = 100;

    /// <summary>The most closed tabs, and the most titles, kept for one chat.</summary>
    public const int MostEach = 60;

    private readonly string? _file;
    private readonly List<(string Chat, Kept Kept)> _chats;

    private PreviewTabMemory(string? file, List<(string, Kept)> chats) => (_file, _chats) = (file, chats);

    /// <summary>What <paramref name="file"/> keeps; nothing when it is missing, unreadable or not the shape it is written in.</summary>
    public static PreviewTabMemory Load(string file)
    {
        var chats = new List<(string, Kept)>();
        try
        {
            using JsonDocument read = JsonDocument.Parse(File.ReadAllText(file));
            if (read.RootElement.ValueKind == JsonValueKind.Object)
            {
                chats.AddRange(read.RootElement.EnumerateObject()
                    .Where(static chat => IsChat(chat.Name) && chat.Value.ValueKind == JsonValueKind.Object)
                    .Select(static chat => (chat.Name, Read(chat.Value))).TakeLast(MostChats));
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or JsonException)
        {
            // Nothing is kept: every tab shows, under its file's name until its page says its title.
            chats.Clear();
        }

        return new PreviewTabMemory(file, chats);
    }

    /// <summary>Kept nowhere, for a test or a window without a data directory.</summary>
    public static PreviewTabMemory InMemory() => new(file: null, []);

    /// <summary>The file of the current user's tabs: <c>desktop\preview-tabs.json</c> in the data directory.</summary>
    public static string FileIn(string dataDirectory) => System.IO.Path.Combine(dataDirectory, "desktop", "preview-tabs.json");

    /// <summary>The stamp <paramref name="key"/> was closed at in <paramref name="chat"/>; null when it was not closed.</summary>
    public long? ClosedAt(string chat, string key) =>
        Find(chat) is { } kept && kept.Closed.TryGetValue(key, out string? stamp) && long.TryParse(stamp, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long seq) ? seq : null;

    /// <summary>The title <paramref name="key"/>'s page last said in <paramref name="chat"/>; null when none was kept.</summary>
    public string? TitleOf(string chat, string key) => Find(chat) is { } kept && kept.Titles.TryGetValue(key, out string? title) ? title : null;

    /// <summary>The owner closed <paramref name="key"/>'s tab, whose latest open was <paramref name="stamp"/>.</summary>
    public void Close(string chat, string key, long stamp) =>
        Change(chat, kept => Put(kept.Closed, key, Math.Max(0, stamp).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The tab of <paramref name="key"/> is back: it is no longer kept as closed.</summary>
    public void Reopen(string chat, string key)
    {
        if (ClosedAt(chat, key) is not null)
        {
            Change(chat, kept => kept.Closed.Remove(key));
        }
    }

    /// <summary>Keeps the title <paramref name="key"/>'s page said, already plain; nothing when it is the same.</summary>
    public void Title(string chat, string key, string title)
    {
        if (!string.Equals(TitleOf(chat, key), title, StringComparison.Ordinal))
        {
            Change(chat, kept => Put(kept.Titles, key, title));
        }
    }

    private Kept? Find(string chat) => _chats.FirstOrDefault(one => string.Equals(one.Chat, chat, StringComparison.Ordinal)).Kept;

    private void Change(string chat, Action<Kept> change)
    {
        if (!IsChat(chat))
        {
            return;
        }

        int at = _chats.FindIndex(one => string.Equals(one.Chat, chat, StringComparison.Ordinal));
        Kept kept = at >= 0 ? _chats[at].Kept : new Kept();
        if (at >= 0)
        {
            _chats.RemoveAt(at);
        }

        change(kept);
        _chats.Add((chat, kept));
        if (_chats.Count > MostChats)
        {
            _chats.RemoveAt(0);
        }

        Save();
    }

    private static void Put(Dictionary<string, string> into, string key, string value)
    {
        _ = into.Remove(key);
        into[key] = value;
        while (into.Count > MostEach)
        {
            _ = into.Remove(into.Keys.First());
        }
    }

    private static bool IsChat(string chat) => chat.Length is > 0 and <= 64 && chat.All(static letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-');

    private static Kept Read(JsonElement chat)
    {
        var kept = new Kept();
        Fill(chat, "closed", kept.Closed, static stamp => stamp.Length is > 0 and <= 19 && stamp.All(char.IsAsciiDigit) ? stamp : null);
        Fill(chat, "titles", kept.Titles, static title => PreviewTabOpens.Plain(title));
        return kept;

        static void Fill(JsonElement chat, string name, Dictionary<string, string> into, Func<string, string?> clean)
        {
            if (!chat.TryGetProperty(name, out JsonElement part) || part.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (JsonProperty pair in part.EnumerateObject().Where(static pair => pair.Name.Length is > 0 and <= 512 && pair.Value.ValueKind == JsonValueKind.String).TakeLast(MostEach))
            {
                if (clean(pair.Value.GetString()!) is { } value)
                {
                    into[pair.Name] = value;
                }
            }
        }
    }

    private void Save()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                foreach ((string chat, Kept kept) in _chats)
                {
                    writer.WriteStartObject(chat);
                    Write(writer, "closed", kept.Closed);
                    Write(writer, "titles", kept.Titles);
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            File.WriteAllBytes(_file, buffer.ToArray());
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // The change holds for this run; it is not kept.
        }
    }

    private static void Write(Utf8JsonWriter writer, string name, Dictionary<string, string> pairs)
    {
        writer.WriteStartObject(name);
        foreach ((string key, string value) in pairs)
        {
            writer.WriteString(key, value);
        }

        writer.WriteEndObject();
    }

    /// <summary>One chat's: closed tabs by key with their stamps, and titles by key.</summary>
    private sealed class Kept
    {
        public Dictionary<string, string> Closed { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Titles { get; } = new(StringComparer.Ordinal);
    }
}
