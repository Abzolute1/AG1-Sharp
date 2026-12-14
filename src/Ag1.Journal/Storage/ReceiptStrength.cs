using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;

namespace Ag1.Journal.Storage;

/// <summary>
/// What a strength receipt measured as the <c>strength</c> column holds it (schema 15): the canonical JSON
/// <c>{caught, changes, sites, survivors: [{after, before, line, path}]}</c>.
/// </summary>
internal static class ReceiptStrength
{
    public static string ToText(StrengthResults results)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("caught", results.Caught);
            writer.WriteNumber("changes", results.Changes);
            writer.WriteNumber("sites", results.Sites);
            writer.WriteStartArray("survivors");
            foreach (StrengthSurvivor survivor in results.Survivors)
            {
                writer.WriteStartObject();
                writer.WriteString("path", survivor.Path);
                writer.WriteNumber("line", survivor.Line);
                writer.WriteString("before", survivor.Before);
                writer.WriteString("after", survivor.After);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(CanonicalJson.Canonicalize(buffer.ToArray()));
    }

    public static StrengthResults FromText(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        return new StrengthResults(
            root.GetProperty("caught").GetInt32(),
            root.GetProperty("changes").GetInt32(),
            root.GetProperty("sites").GetInt32(),
            [.. root.GetProperty("survivors").EnumerateArray().Select(static survivor => new StrengthSurvivor(
                survivor.GetProperty("path").GetString()!,
                survivor.GetProperty("line").GetInt32(),
                survivor.GetProperty("before").GetString()!,
                survivor.GetProperty("after").GetString()!))]);
    }
}
