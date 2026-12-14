using System.Text.Json;

namespace Ag1.LiveSmoke;

/// <summary>
/// What the extended scenarios read from a request body before it is sent, as names and short harness words, never the conversation's
/// text: the names of the tools it offers; which of the stage's probes (a planted fact, a stub's marker, the web envelope's marker)
/// appear in any of its strings; which harness-state sections its last message shows; and the reasons a compaction request gives for
/// rejecting the previous summary. The body is read as JSON, because the product's writer escapes <c>&lt;</c> and <c>&gt;</c>.
/// </summary>
internal static class BodyProbe
{
    /// <summary>The words a second summary request starts its reasons with (<c>src/Ag1.Kernel/Context/FormRenderer.cs</c>).</summary>
    public const string RejectionMarker = "Your previous summary was rejected: ";

    private const int MaxRejection = 1_000;

    private static readonly string[] Sections = ["harness-state", "goal", "focus", "task_state", "todo", "leases", "subagents", "episodes", "memory", "inspection"];

    /// <summary>The tool names, the probes found, the tail's sections and the rejection reasons of <paramref name="body"/>.</summary>
    public static (IReadOnlyList<string> Tools, IReadOnlyList<string> Found, IReadOnlyList<string> Tail, string? Rejection) Read(ReadOnlyMemory<byte> body, IReadOnlyList<KeyValuePair<string, string>> probes)
    {
        ArgumentNullException.ThrowIfNull(probes);
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;
        var tools = new List<string>();
        if (root.TryGetProperty("tools", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            tools.AddRange(list.EnumerateArray().Select(static tool => tool.ValueKind == JsonValueKind.Object && tool.TryGetProperty("name", out JsonElement name) ? name.GetString() ?? "?" : "?"));
        }

        var strings = new List<string>();
        var last = new List<string>();
        string? rejection = null;
        if (root.TryGetProperty("messages", out JsonElement messages) && messages.ValueKind == JsonValueKind.Array)
        {
            int count = messages.GetArrayLength();
            int index = 0;
            foreach (JsonElement message in messages.EnumerateArray())
            {
                Collect(message, index == count - 1 ? last : strings);
                index++;
            }
        }

        strings.AddRange(last);
        if (root.TryGetProperty("system", out JsonElement system))
        {
            Collect(system, strings);
        }

        string[] found = [.. probes.Where(probe => probe.Value.Length > 0 && strings.Exists(text => text.Contains(probe.Value, StringComparison.Ordinal))).Select(static probe => probe.Key)];
        string[] tail = [.. Sections.Where(section => last.Exists(text => text.Contains("<" + section + ">", StringComparison.Ordinal)))];
        if (tools is ["submit_summary"])
        {
            foreach (string text in last)
            {
                int at = text.IndexOf(RejectionMarker, StringComparison.Ordinal);
                if (at >= 0)
                {
                    string reasons = text[(at + RejectionMarker.Length)..].Trim();
                    rejection = reasons.Length <= MaxRejection ? reasons : reasons[..MaxRejection] + "...";
                }
            }
        }

        return (tools, found, tail, rejection);
    }

    private static void Collect(JsonElement element, List<string> into)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                into.Add(element.GetString() ?? string.Empty);
                break;
            case JsonValueKind.Object:
                foreach (JsonProperty member in element.EnumerateObject())
                {
                    Collect(member.Value, into);
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Collect(item, into);
                }

                break;
            default:
                break;
        }
    }
}
