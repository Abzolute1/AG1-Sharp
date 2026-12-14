using Ag1.Contracts.Model;

namespace Ag1.Testing.Models;

/// <summary>
/// The prefix rule of design spec §7.12.1 (invariant CV-1, AC-3.19) as a check over the requests a session
/// made: the stable head and the history of each request are, byte for byte, the beginning of the next. The
/// last message of a request is its request-local tail and is not part of that.
/// </summary>
public static class RequestPrefix
{
    /// <summary>What breaks the rule in <paramref name="requests"/>, in order; empty when nothing does.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<ModelRequest> requests)
    {
        var problems = new List<string>();
        for (int next = 1; next < requests.Count; next++)
        {
            ModelRequest earlier = requests[next - 1];
            ModelRequest later = requests[next];
            int history = earlier.Messages.Count - 1;
            if (!string.Equals(earlier.System, later.System, StringComparison.Ordinal))
            {
                problems.Add($"request {next + 1}: the system prompt differs from the request before");
            }

            if (!string.Equals(earlier.Instructions, later.Instructions, StringComparison.Ordinal))
            {
                problems.Add($"request {next + 1}: the project instructions differ from the request before");
            }

            if (!ModelCodec.EncodeTools(earlier.Tools).AsSpan().SequenceEqual(ModelCodec.EncodeTools(later.Tools)))
            {
                problems.Add($"request {next + 1}: the tool definitions differ from the request before");
            }

            if (later.Messages.Count - 1 < history)
            {
                problems.Add($"request {next + 1}: its history is shorter than that of the request before");
                continue;
            }

            int changed = Enumerable.Range(0, history).FirstOrDefault(at => !SameBytes(earlier.Messages[at], later.Messages[at]), -1);
            if (changed >= 0)
            {
                problems.Add($"request {next + 1}: message {changed + 1} differs from the request before");
            }

            // A request that was answered stays in the history with its tail where it was sent (audit 2026-12-02, V1).
            if (history < later.Messages.Count - 1 && later.Messages[history] is TailMessage recorded && !SameBytes(earlier.Messages[history], recorded))
            {
                problems.Add($"request {next + 1}: the harness state recorded at message {history + 1} is not the one the request before sent");
            }
        }

        return problems;
    }

    /// <summary>Whether two messages encode to the same bytes.</summary>
    public static bool SameBytes(ModelMessage one, ModelMessage other) =>
        ModelCodec.EncodeMessage(one).AsSpan().SequenceEqual(ModelCodec.EncodeMessage(other));
}
