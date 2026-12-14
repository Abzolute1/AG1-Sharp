using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;

namespace Ag1.Journal.Storage;

/// <summary>
/// What a review receipt came to as the <c>review</c> column holds it (schema 15): the canonical JSON
/// <c>{checked, dropped, findings, reason?, requests, verdictCalls}</c>.
/// </summary>
internal static class ReceiptReview
{
    public static string ToText(ReviewResults results)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("findings", results.Findings);
            writer.WriteNumber("checked", results.Checked);
            writer.WriteNumber("dropped", results.Dropped);
            writer.WriteNumber("verdictCalls", results.VerdictCalls);
            writer.WriteNumber("requests", results.Requests);
            if (results.Reason is { } reason)
            {
                writer.WriteString("reason", reason);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(CanonicalJson.Canonicalize(buffer.ToArray()));
    }

    public static ReviewResults FromText(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        return new ReviewResults(
            root.GetProperty("findings").GetInt32(),
            root.GetProperty("checked").GetInt32(),
            root.GetProperty("dropped").GetInt32(),
            root.GetProperty("verdictCalls").GetInt32(),
            root.GetProperty("requests").GetInt32(),
            root.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() : null);
    }
}
