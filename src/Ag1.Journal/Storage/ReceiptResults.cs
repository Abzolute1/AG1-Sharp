using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;

namespace Ag1.Journal.Storage;

/// <summary>
/// A receipt's certified test results as the <c>results</c> column holds them (schema 7; plan revision 60,
/// design notes B5): the canonical JSON <c>{failedTests, skipped, total}</c>.
/// </summary>
internal static class ReceiptResults
{
    public static string ToText(TestResults results)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("failedTests");
            foreach (string test in results.FailedTests)
            {
                writer.WriteStringValue(test);
            }

            writer.WriteEndArray();
            writer.WriteNumber("skipped", results.Skipped);
            writer.WriteNumber("total", results.Total);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(CanonicalJson.Canonicalize(buffer.ToArray()));
    }

    public static TestResults FromText(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        return new TestResults(
            root.GetProperty("total").GetInt32(),
            root.GetProperty("skipped").GetInt32(),
            [.. root.GetProperty("failedTests").EnumerateArray().Select(static test => test.GetString()!)]);
    }
}
