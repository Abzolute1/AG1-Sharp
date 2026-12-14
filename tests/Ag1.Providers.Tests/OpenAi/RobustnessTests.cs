using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Testing.Providers;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// What an OpenAI-compatible server says that the table did not foresee (audit 2026-12-02, P8 and P3): a finish reason it does not
/// know keeps the complete answer, a tool call without an index is placed by its id or continues the last call, and a failed
/// response keeps the server's words and the request id, which never decide its class.
/// </summary>
public sealed class RobustnessTests
{
    private const string Text = "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"x\"},\"finish_reason\":null}]}\n\n";
    private const string Done = "data: [DONE]\n\n";
    private const string Call0 = "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"type\":\"function\",\"function\":{\"name\":\"ls\",\"arguments\":\"\"}}]}}]}\n\n";

    [Theory]
    [InlineData("function_call", false, StopReason.ToolUse)]
    [InlineData("eos", false, StopReason.EndTurn)]
    [InlineData("tool_use", true, StopReason.ToolUse)]
    [InlineData("a_reason_from_next_year", true, StopReason.ToolUse)]
    public async Task A_finish_reason_the_table_does_not_know_keeps_the_complete_answer(string reason, bool called, StopReason expected)
    {
        // Audit 2026-12-02, P8: the answer is complete; its reason is read from the answer itself, never a reason to lose it.
        string finish = "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"" + reason + "\"}]}\n\n";

        (List<ModelEvent> events, int ignored) = await ConformanceTests.ReadAsync(Encoding.UTF8.GetBytes((called ? Call0 : Text) + finish + Done), static () => int.MaxValue);

        Assert.Empty(events.OfType<Error>());
        Assert.Equal(new Stop(expected), events[^1]);
        Assert.Equal(string.Equals(reason, "function_call", StringComparison.Ordinal) ? 0 : 1, ignored);
    }

    [Fact]
    public async Task A_tool_call_without_an_index_is_placed_by_its_id_or_continues_the_last_call()
    {
        // Audit 2026-12-02, P8: some OpenAI-compatible servers leave the index out.
        string body = "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"id\":\"a\",\"function\":{\"name\":\"ls\",\"arguments\":\"{\\\"p\\\"\"}}]}}]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"function\":{\"arguments\":\":1}\"}}]}}]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"id\":\"b\",\"function\":{\"name\":\"read\",\"arguments\":\"{}\"}}]}}]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"id\":\"a\",\"function\":{\"arguments\":\"\"}}]}}]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"tool_calls\"}]}\n\n"
            + Done;

        List<ModelEvent> events = await StreamTests.CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new ToolCallStart("a", "ls"), new ToolCallArgsDelta("a", "{\"p\""), new ToolCallArgsDelta("a", ":1}"),
                new ToolCallStart("b", "read"), new ToolCallArgsDelta("b", "{}"),
                new ToolCallEnd("a"), new ToolCallEnd("b"), new Stop(StopReason.ToolUse),
            ],
            events);
        Assert.Equal(
            [new Error(ErrorClass.External, "AG1-PRV-002")],
            await StreamTests.CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"function\":{\"arguments\":\"{}\"}}]}}]}\n\n" + Done))));
    }

    [Fact]
    public async Task A_failed_response_keeps_the_server_s_words_and_the_request_id_of_its_body_or_headers()
    {
        // Audit 2026-12-02, P3.
        byte[] body = Encoding.UTF8.GetBytes("""{"error":{"message":"model 'qwen3' not found, try pulling it first","type":"not_found_error"},"request_id":"in-body"}""");
        var headed = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream(body), 404, "application/json", new KeyValuePair<string, string>("x-request-id", "in-header"))));

        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-019", Message: "model 'qwen3' not found, try pulling it first", RequestId: "in-body")], await StreamTests.CollectAsync(ScriptedEgress.Serving(body, status: 404)));
        Assert.Equal("in-header", Assert.IsType<Error>(Assert.Single(await StreamTests.CollectAsync(headed))).RequestId);
        Assert.Equal(
            [new Error(ErrorClass.Transient, "AG1-PRV-017", Message: "Bad Gateway: upstream down")],
            await StreamTests.CollectAsync(ScriptedEgress.Serving("  Bad Gateway:\r\n upstream down  "u8.ToArray(), status: 502, contentType: "text/plain")));
    }
}
