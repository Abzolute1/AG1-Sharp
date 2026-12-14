using System.Text.Json;

namespace Ag1.Kernel.Verification;

/// <summary>
/// How a runner's output gives its results (design spec AC-4.13; plan revision 60, design notes
/// B1): an expression naming each test that did not pass, in the group <c>test</c>, and three for the runner's counts of
/// failed, all and skipped tests, each in the group <c>count</c> and read from the last line it matches. A profile has one
/// only where a real run of its runner was recorded and read.
/// </summary>
/// <param name="FailedTest">A line naming a test that did not pass.</param>
/// <param name="Failed">The runner's count of failed tests.</param>
/// <param name="Total">Its count of tests.</param>
/// <param name="Skipped">Its count of skipped tests.</param>
internal sealed record ResultsFormat(string FailedTest, string Failed, string Total, string Skipped)
{
    /// <summary>The format a profile's <c>results</c> member states, or null when it has none.</summary>
    public static ResultsFormat? Read(JsonElement profile) =>
        profile.TryGetProperty("results", out JsonElement results)
            ? new ResultsFormat(
                results.GetProperty("failedTest").GetString()!,
                results.GetProperty("failed").GetString()!,
                results.GetProperty("total").GetString()!,
                results.GetProperty("skipped").GetString()!)
            : null;

    /// <summary>Writes the format into a definition digest (B3), as <c>results</c>.</summary>
    public void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("results");
        writer.WriteString("failed", Failed);
        writer.WriteString("failedTest", FailedTest);
        writer.WriteString("skipped", Skipped);
        writer.WriteString("total", Total);
        writer.WriteEndObject();
    }
}
