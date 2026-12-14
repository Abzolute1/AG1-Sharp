using System.Globalization;
using System.Text.Json;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The page's console as the DevTools protocol reports it (plan revision 167): <c>Runtime.consoleAPICalled</c> for what the page logged,
/// <c>Runtime.exceptionThrown</c> for what it threw and nobody caught, <c>Log.entryAdded</c> for what the browser itself said of it (a
/// file not found, a rule of the page's policy). Each becomes one <see cref="PreviewLine"/>.
/// </summary>
public static class PreviewDevTools
{
    /// <summary>The event of what the page logged.</summary>
    public const string ConsoleCalled = "Runtime.consoleAPICalled";

    /// <summary>The event of what the page threw.</summary>
    public const string ExceptionThrown = "Runtime.exceptionThrown";

    /// <summary>The event of what the browser said of the page.</summary>
    public const string LogEntry = "Log.entryAdded";

    /// <summary>The events the pane listens to.</summary>
    public static IReadOnlyList<string> Events { get; } = [ConsoleCalled, ExceptionThrown, LogEntry];

    private const int MostText = 2_000;

    /// <summary>The line an event of <paramref name="name"/> with <paramref name="json"/> as its parameters makes; null for one that makes none.</summary>
    public static PreviewLine? Line(string name, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        return name switch
        {
            ConsoleCalled => Logged(root),
            ExceptionThrown when root.TryGetProperty("exceptionDetails", out JsonElement details) => new PreviewLine("error", Cut(Thrown(details)), Where(details)),
            LogEntry when root.TryGetProperty("entry", out JsonElement entry) => new PreviewLine(Kind(Text(entry, "level")), Cut(Text(entry, "text")), Where(entry)),
            _ => null,
        };
    }

    /// <summary>
    /// Where an event of <paramref name="name"/> came from, for a board to tell its frames apart (plan revision 177): the script context it
    /// was logged or thrown in, and for what the browser said, the address it said it of; each null when the event does not say.
    /// </summary>
    public static (long? Context, string? Address) Source(string name, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        JsonElement? holder = name switch
        {
            ConsoleCalled => root,
            ExceptionThrown when root.TryGetProperty("exceptionDetails", out JsonElement details) => details,
            LogEntry when root.TryGetProperty("entry", out JsonElement entry) => entry,
            _ => null,
        };
        if (holder is not { } at)
        {
            return (null, null);
        }

        long? context = at.TryGetProperty("executionContextId", out JsonElement id) && id.TryGetInt64(out long number) ? number : null;
        string address = Text(at, "url");
        return (context, address.Length == 0 ? null : address);
    }

    private static PreviewLine Logged(JsonElement root)
    {
        string text = root.TryGetProperty("args", out JsonElement args) && args.ValueKind == JsonValueKind.Array
            ? string.Join(' ', args.EnumerateArray().Select(Argument))
            : string.Empty;
        JsonElement? frame = root.TryGetProperty("stackTrace", out JsonElement stack) && stack.TryGetProperty("callFrames", out JsonElement frames) && frames.GetArrayLength() > 0 ? frames[0] : null;
        return new PreviewLine(Kind(Text(root, "type")), Cut(text), frame is { } first ? Where(first) : null);
    }

    private static string Argument(JsonElement argument) =>
        argument.TryGetProperty("value", out JsonElement value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText()
            : argument.TryGetProperty("unserializableValue", out JsonElement unserializable) ? unserializable.GetString() ?? string.Empty
            : Text(argument, "description");

    private static string Thrown(JsonElement details) =>
        details.TryGetProperty("exception", out JsonElement exception) && Text(exception, "description") is { Length: > 0 } description ? description : Text(details, "text");

    /// <summary>The console's level in one word: <c>warning</c> is <c>warn</c>, as the page wrote it.</summary>
    private static string Kind(string level) => level switch
    {
        "warning" => "warn",
        "" => "log",
        _ => level,
    };

    /// <summary>The file and line a line came from: the path on the page's own server, or the whole address of another.</summary>
    private static string? Where(JsonElement at)
    {
        string url = Text(at, "url");
        if (url.Length == 0)
        {
            return null;
        }

        string file = Uri.TryCreate(url, UriKind.Absolute, out Uri? address) && address.IsLoopback ? address.AbsolutePath.TrimStart('/') : url;
        return at.TryGetProperty("lineNumber", out JsonElement line) && line.TryGetInt32(out int number)
            ? string.Create(CultureInfo.InvariantCulture, $"{file}:{number + 1}")
            : file;
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static string Cut(string text) => text.Length <= MostText ? text : string.Concat(text.AsSpan(0, MostText), "…");
}
