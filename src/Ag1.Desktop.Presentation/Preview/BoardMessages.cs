using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The messages between the mockup board's page and the desktop (design spec P9.0b, plan revision 177). What the board says is read
/// strictly: at most <see cref="MostCharacters"/> characters, one of four kinds, every member known and of its type, every number finite and
/// in bounds, every file a mockup's name; anything else is no message at all. What the desktop says is written here too, so the board's
/// script only ever reads shapes it knows.
/// </summary>
public static class BoardMessages
{
    /// <summary>The longest message the desktop reads from the board.</summary>
    public const int MostCharacters = 256 * 1024;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 8 };

    /// <summary>The longest text a mockup's sendPrompt puts in the message box (2026-12-10).</summary>
    public const int MostPrompt = 500;

    /// <summary>The message <paramref name="json"/> is; null when it is none the board sends, or breaks a bound.</summary>
    public static BoardMessage? Parse(string? json)
    {
        if (json is null || json.Length > MostCharacters)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json, Options);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return type.GetString() switch
            {
                "ready" when Only(root, "type", "folder") && Text(root, "folder", 4_096) is { } folder => new BoardReady(folder),
                "pick" when Only(root, "type", "file") => Pick(root),
                "away" when Only(root, "type", "address") && Text(root, "address", 2_048) is { } address && Uri.TryCreate(address, UriKind.Absolute, out Uri? to) && to.Scheme is "http" or "https" => new BoardAway(address),
                "open" when Only(root, "type", "file") && Mockup(root, "file") is { } file => new BoardOpen(file),
                "state" when Only(root, "type", "view", "selected", "frames") => State(root),

                // The session's board of mockups (2026-12-10): a mockup's sendPrompt, which the board passes on from its own frames alone,
                // and the owner's Approve and Ask for changes on a frame's label, each naming the version the frame shows.
                "prompt" when Only(root, "type", "file", "text") && Mockup(root, "file") is { } file && Text(root, "text", MostPrompt) is { } text && !string.IsNullOrWhiteSpace(text)
                    => new BoardPrompt(file, text),
                "approve" when Only(root, "type", "file", "version") && Mockup(root, "file") is { } file && Version(root) is { } version => new BoardApprove(file, version),
                "keep" when Only(root, "type", "file", "version") && Mockup(root, "file") is { } file && Version(root) is { } version => new BoardKeep(file, version),
                "ask" when Only(root, "type", "file", "version") && Mockup(root, "file") is { } file && Version(root) is { } version => new BoardAsk(file, version),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What the Host keeps of a state: each frame's place, its size only where the owner set it, and the view.</summary>
    public static BoardLayoutBody Layout(BoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new BoardLayoutBody([.. state.Frames.Select(static frame => frame.Sized
            ? new BoardFrameBody(frame.File, frame.X, frame.Y, frame.Width, frame.Height)
            : new BoardFrameBody(frame.File, frame.X, frame.Y))], state.View);
    }

    /// <summary>Tells the board to select <paramref name="file"/>.</summary>
    public static string Select(string file) => Write(writer =>
    {
        writer.WriteString("type", "select");
        writer.WriteString("file", file);
    });

    /// <summary>
    /// Tells the board to fit as the header's Fit does, the selected frame or else everything (<c>fit</c>); to fit everything, as after the
    /// pane changes width (<c>fitAll</c>); to go to 100% (<c>actual</c>); to fit the selected frame (<c>fitSelected</c>); or to end the use
    /// of a frame (<c>release</c>).
    /// </summary>
    public static string Command(string name) => Write(writer =>
    {
        writer.WriteString("type", "command");
        writer.WriteString("name", name);
    });

    /// <summary>Tells the board which frames have a script error or did not load, in a few words each.</summary>
    public static string Marks(IEnumerable<(string File, string Text)> marks) => Write(writer =>
    {
        writer.WriteString("type", "marks");
        writer.WriteStartArray("frames");
        foreach ((string file, string text) in marks)
        {
            writer.WriteStartObject();
            writer.WriteString("file", file);
            writer.WriteString("text", text);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    });

    /// <summary>Tells the board the app's theme: its colours by role, each <c>#rrggbb</c>, and whether it is dark.</summary>
    public static string Theme(IReadOnlyDictionary<string, string> colors, bool dark) => Write(writer =>
    {
        ArgumentNullException.ThrowIfNull(colors);
        writer.WriteString("type", "theme");
        writer.WriteBoolean("dark", dark);
        writer.WriteStartObject("colors");
        foreach ((string role, string color) in colors.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WriteString(role, color);
        }

        writer.WriteEndObject();
    });

    private static BoardState? State(JsonElement root)
    {
        if (!root.TryGetProperty("view", out JsonElement view) || view.ValueKind != JsonValueKind.Object || !Only(view, "x", "y", "zoom")
            || Number(view, "x") is not { } x || Number(view, "y") is not { } y || Number(view, "zoom") is not { } zoom
            || !BoardLayouts.IsPlace(x) || !BoardLayouts.IsPlace(y) || !BoardLayouts.IsZoom(zoom))
        {
            return null;
        }

        if (!root.TryGetProperty("frames", out JsonElement list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > BoardLayouts.MostFrames)
        {
            return null;
        }

        var frames = new List<BoardFrameState>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement one in list.EnumerateArray())
        {
            if (one.ValueKind != JsonValueKind.Object || !Only(one, "file", "x", "y", "width", "height", "sized", "title", "loaded", "version", "versions")
                || Mockup(one, "file") is not { } file || !seen.Add(file)
                || Number(one, "x") is not { } left || Number(one, "y") is not { } top || !BoardLayouts.IsPlace(left) || !BoardLayouts.IsPlace(top)
                || Number(one, "width") is not { } width || Number(one, "height") is not { } height || !BoardLayouts.IsSide(width) || !BoardLayouts.IsSide(height)
                || Flag(one, "sized") is not { } sized || Flag(one, "loaded") is not { } loaded
                || Text(one, "title", BoardLayouts.LongestTitle) is not { } title
                || !Versions(one, out int? version, out int versions))
            {
                return null;
            }

            frames.Add(new BoardFrameState(file, left, top, width, height, sized, title, loaded) { Version = version, Versions = versions });
        }

        string? selected = null;
        if (root.TryGetProperty("selected", out JsonElement chosen) && chosen.ValueKind != JsonValueKind.Null)
        {
            selected = Mockup(root, "selected");
            if (selected is null || !seen.Contains(selected))
            {
                return null;
            }
        }

        return new BoardState(new BoardViewBody(x, y, zoom), selected, frames);
    }

    /// <summary>
    /// A frame's version and count of versions on the session's board of mockups (2026-12-10): both or neither, each a whole number from 1
    /// to <see cref="MockupLimits.MostVersions"/>, the version no more than the count. False for anything else.
    /// </summary>
    private static bool Versions(JsonElement frame, out int? version, out int versions)
    {
        (version, versions) = (null, 0);
        bool shown = frame.TryGetProperty("version", out JsonElement one);
        bool counted = frame.TryGetProperty("versions", out JsonElement all);
        if (!shown && !counted)
        {
            return true;
        }

        if (!shown || !counted || one.ValueKind != JsonValueKind.Number || all.ValueKind != JsonValueKind.Number || !one.TryGetInt32(out int at) || !all.TryGetInt32(out int count) || count is < 1 or > MockupLimits.MostVersions || at < 1 || at > count)
        {
            return false;
        }

        (version, versions) = (at, count);
        return true;
    }

    /// <summary>Tells the session's board of mockups to show <paramref name="file"/> at <paramref name="version"/> or later, fitted and selected.</summary>
    public static string Show(string file, int version) => Write(writer =>
    {
        writer.WriteString("type", "show");
        writer.WriteString("file", file);
        writer.WriteNumber("version", version);
    });

    /// <summary>Whether <paramref name="element"/> has no member but <paramref name="names"/>, and none twice.</summary>
    private static bool Only(JsonElement element, params string[] names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!names.Contains(property.Name, StringComparer.Ordinal) || !seen.Add(property.Name))
            {
                return false;
            }
        }

        return true;
    }

    private static string? Text(JsonElement element, string name, int most) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Length <= most ? text : null;

    /// <summary>A pick of one mockup, or of none when its file is null; null when the file is neither null nor a mockup's name.</summary>
    private static BoardPick? Pick(JsonElement root) =>
        !root.TryGetProperty("file", out JsonElement named) ? null
            : named.ValueKind == JsonValueKind.Null ? new BoardPick(null)
            : Mockup(root, "file") is { } file ? new BoardPick(file) : null;

    /// <summary>A mockup's version, a whole number from 1 to <see cref="MockupLimits.MostVersions"/>; null for anything else.</summary>
    private static int? Version(JsonElement element) =>
        element.TryGetProperty("version", out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int version) && version is >= 1 and <= MockupLimits.MostVersions
            ? version
            : null;

    private static string? Mockup(JsonElement element, string name) => Text(element, name, 255) is { } file && BoardLayouts.IsMockupName(file) ? file : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null;

    private static bool? Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    private static string Write(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
