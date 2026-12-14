using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The preview's answers in words (plan revision 167): what the DevTools protocol returned for a script, the facts of the page's text and
/// canvases, and the console and requests since the last read, each as plain text the model reads.
/// </summary>
public static class PreviewReads
{
    /// <summary>The value <c>Runtime.evaluate</c> returned, or the words of what the script threw.</summary>
    public static (JsonElement? Value, string? Thrown) Evaluated(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.TryGetProperty("exceptionDetails", out JsonElement details))
        {
            string thrown = details.TryGetProperty("exception", out JsonElement exception) && exception.TryGetProperty("description", out JsonElement description) && description.ValueKind == JsonValueKind.String
                ? description.GetString()!
                : details.TryGetProperty("text", out JsonElement text) ? text.GetString() ?? "an error" : "an error";
            return (null, thrown);
        }

        if (!root.TryGetProperty("result", out JsonElement result))
        {
            return (null, null);
        }

        if (result.TryGetProperty("value", out JsonElement value))
        {
            return (value.Clone(), null);
        }

        // A value that cannot be sent as JSON (NaN, Infinity, a big integer) comes as its text; a function or a node by its description.
        string? described = result.TryGetProperty("unserializableValue", out JsonElement unserializable) ? unserializable.GetString()
            : result.TryGetProperty("description", out JsonElement about) ? about.GetString() : null;
        return (described is null ? null : StringElement(described), null);
    }

    private static JsonElement StringElement(string text)
    {
        using JsonDocument document = JsonDocument.Parse("\"" + JsonEncodedText.Encode(text).Value + "\"");
        return document.RootElement.Clone();
    }

    /// <summary>What a model's script returned, as the model reads it: a string as it is, anything else as JSON.</summary>
    public static string ScriptResult(JsonElement? value) => value switch
    {
        null => "The script returned nothing (undefined). Use return to send a value back.",
        { ValueKind: JsonValueKind.String } text => text.GetString()!,
        { } other => other.GetRawText(),
    };

    /// <summary>The page's title, address, visible text and canvases, from what <see cref="PreviewScripts.Text"/> returned.</summary>
    public static string Text(JsonElement facts)
    {
        var text = new StringBuilder();
        string title = Field(facts, "title");
        text.Append("Title: ").AppendLine(title.Length == 0 ? "(none)" : title);
        text.Append("Address: ").AppendLine(Field(facts, "url"));
        if (facts.TryGetProperty("canvases", out JsonElement canvases) && canvases.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement canvas in canvases.EnumerateArray())
            {
                text.AppendLine(Canvas(canvas));
            }
        }

        string visible = Field(facts, "text").Trim();
        text.AppendLine().AppendLine(visible.Length == 0 ? "(the page shows no text)" : visible);
        if (facts.TryGetProperty("cut", out JsonElement cut) && cut.TryGetInt32(out int more) && more > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"[cut: {more} more characters were not read]");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>Lines since the last read, numbered as they came, with how many older ones were dropped; <paramref name="none"/> when none.</summary>
    public static string Lines(IReadOnlyList<PreviewLine> lines, int dropped, string none)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0 && dropped == 0)
        {
            return none;
        }

        var text = new StringBuilder();
        if (dropped > 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"[{dropped} older lines were dropped]");
        }

        foreach (PreviewLine line in lines)
        {
            text.AppendLine(line.ToString());
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>How many errors and warnings the console holds, for the answer to an open or a reload; empty when none.</summary>
    public static string ConsoleCount(IReadOnlyList<PreviewLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int errors = lines.Count(static line => line.Kind is "error" or "assert");
        int warnings = lines.Count(static line => line.Kind is "warn" or "warning");
        return errors + warnings == 0
            ? "The console has no errors or warnings."
            : string.Create(CultureInfo.InvariantCulture, $"The console has {errors} {(errors == 1 ? "error" : "errors")} and {warnings} {(warnings == 1 ? "warning" : "warnings")}; read them with console.");
    }

    private static string Canvas(JsonElement canvas)
    {
        var line = new StringBuilder("Canvas");
        if (canvas.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String)
        {
            line.Append(" #").Append(id.GetString());
        }

        line.Append(CultureInfo.InvariantCulture, $" {Number(canvas, "width")}x{Number(canvas, "height")}, shown {Number(canvas, "shownWidth")}x{Number(canvas, "shownHeight")}");
        if (canvas.TryGetProperty("error", out JsonElement error))
        {
            return line.Append(": its pixels could not be read (").Append(error.GetString()).Append(')').ToString();
        }

        if (canvas.TryGetProperty("colours", out JsonElement colours) && colours.ValueKind == JsonValueKind.Array)
        {
            line.Append("; colours ").Append(string.Join(", ", colours.EnumerateArray().Select(static pair => string.Create(CultureInfo.InvariantCulture, $"{pair[0].GetString()} {pair[1].GetInt32()}%"))));
        }

        if (canvas.TryGetProperty("box", out JsonElement box) && box.ValueKind == JsonValueKind.Array)
        {
            int[] b = [.. box.EnumerateArray().Select(static value => value.GetInt32())];
            line.Append(CultureInfo.InvariantCulture, $"; drawing fills {b[0]},{b[1]} to {b[2]},{b[3]}");
        }
        else
        {
            line.Append("; one colour only, nothing drawn on it");
        }

        return line.ToString();
    }

    private static string Field(JsonElement facts, string name) =>
        facts.ValueKind == JsonValueKind.Object && facts.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static string Number(JsonElement facts, string name) =>
        facts.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetRawText() : "?";
}
