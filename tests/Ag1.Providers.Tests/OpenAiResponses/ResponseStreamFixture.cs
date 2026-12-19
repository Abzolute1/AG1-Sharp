using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAiResponses;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.OpenAiResponses;

internal static class ResponseStreamFixture
{
    internal const string Created = """{"type":"response.created","response":{"id":"resp_1","object":"response","status":"in_progress","output":[],"usage":null},"sequence_number":0}""";
    internal const string Message = """{"type":"response.output_item.added","output_index":0,"item":{"id":"msg_1","status":"in_progress","type":"message","role":"assistant","content":[]},"sequence_number":1}""";
    internal const string MessageDone = """{"type":"response.output_item.done","output_index":0,"item":{"id":"msg_1","status":"completed","type":"message","role":"assistant","content":[]},"sequence_number":9}""";
    internal const string UsageJson = """{"input_tokens":12,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0},"output_tokens":3,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":15}""";
    internal const string ReasoningDone = """{"id":"rs_1","type":"reasoning","summary":[{"type":"summary_text","text":"Look first."},{"type":"summary_text","text":"Then act."}],"encrypted_content":"gAAAAB+/x=="}""";

    internal static readonly ModelRequest Request = new("s", [new UserMessage("Hi.")], [], 1_000, ModelEffort.None);
    internal static readonly ProviderProfile ResponsesProfile = new("openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com/v1"), "gpt-6.2-astra", 400_000, 128_000, SecretRef: "openai");

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Each JSON event as an SSE event named by its type.</summary>
    internal static string Stream(params string[] events)
    {
        var body = new StringBuilder();
        foreach (string data in events)
        {
            using JsonDocument parsed = JsonDocument.Parse(data);
            body.Append("event: ").Append(parsed.RootElement.GetProperty("type").GetString()).Append('\n').Append("data: ").Append(data).Append("\n\n");
        }

        return body.ToString();
    }

    internal static string Text(string delta, int index = 0) =>
        "{\"type\":\"response.output_text.delta\",\"item_id\":\"msg_1\",\"output_index\":" + index + ",\"content_index\":0,\"delta\":\"" + Escaped(delta) + "\",\"sequence_number\":3,\"logprobs\":[]}";

    /// <summary>Text as the inside of a JSON string.</summary>
    internal static string Escaped(string text) => JsonEncodedText.Encode(text).ToString();

    internal static string Call(int index, string itemId, string callId, string name) =>
        "{\"type\":\"response.output_item.added\",\"output_index\":" + index + ",\"item\":{\"id\":\"" + itemId + "\",\"type\":\"function_call\",\"status\":\"in_progress\",\"arguments\":\"\",\"call_id\":\"" + callId + "\",\"name\":\"" + name + "\"},\"sequence_number\":2}";

    internal static string CallDone(int index, string itemId, string callId, string name, string escapedArguments) =>
        "{\"type\":\"response.output_item.done\",\"output_index\":" + index + ",\"item\":{\"id\":\"" + itemId + "\",\"type\":\"function_call\",\"status\":\"completed\",\"arguments\":\"" + escapedArguments + "\",\"call_id\":\"" + callId + "\",\"name\":\"" + name + "\"},\"sequence_number\":8}";

    internal static string Completed(string usage) =>
        "{\"type\":\"response.completed\",\"response\":{\"id\":\"resp_1\",\"object\":\"response\",\"status\":\"completed\",\"error\":null,\"incomplete_details\":null,\"store\":false,\"usage\":" + usage + "},\"sequence_number\":99}";

    internal static string Incomplete(string details, string usage) =>
        "{\"type\":\"response.incomplete\",\"response\":{\"id\":\"resp_1\",\"object\":\"response\",\"status\":\"incomplete\",\"error\":null,\"incomplete_details\":" + details + ",\"usage\":" + usage + "},\"sequence_number\":99}";

    internal static async Task<(List<ModelEvent> Events, int Ignored)> ReadAsync(string body, Func<int>? chunks = null)
    {
        ScriptedEgress egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), chunks);
        var events = new List<ModelEvent>();
        await using var reader = new ProviderStream(egress, ResponsesRequest.Build(Request, ResponsesProfile), new ResponsesEvents(), ResponsesProfile, new FakeTimeProvider(), Ct);
        while (await reader.NextAsync() is { } next)
        {
            // The digest of the body that left is the first event of every answer; the tests of the answer itself leave it aside (V15).
            if (next is not RequestSent)
            {
                events.Add(next);
            }
        }

        return (events, reader.Ignored);
    }

    internal static async Task<List<ModelEvent>> CollectAsync(ScriptedEgress egress)
    {
        var provider = new ResponsesProvider(egress, new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, ResponsesProfile, Ct))
        {
            // The digest of the body that left is the first event of every answer; the tests of the answer itself leave it aside (V15).
            if (one is not RequestSent)
            {
                events.Add(one);
            }
        }

        return events;
    }
}
