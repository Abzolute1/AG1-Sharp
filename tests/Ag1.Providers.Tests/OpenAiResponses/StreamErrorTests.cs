using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Testing.Providers;
using static Ag1.Providers.Tests.OpenAiResponses.ResponseStreamFixture;

namespace Ag1.Providers.Tests.OpenAiResponses;

/// <summary>Service failures, malformed responses and incomplete streams.</summary>
public sealed class StreamErrorTests
{
    [Theory]
    [InlineData("server_error", "The model failed to generate a response.", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData("rate_limit_exceeded", "Rate limit reached.", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData("context_length_exceeded", "Your input exceeds the context window of this model.", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData("invalid_prompt", "Invalid prompt.", "AG1-PRV-019", ErrorClass.External)]
    public async Task A_failed_response_is_one_error_classified_by_its_code_with_its_words(string code, string message, string expected, ErrorClass errorClass)
    {
        string failed = "{\"type\":\"response.failed\",\"response\":{\"id\":\"resp_1\",\"status\":\"failed\",\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\"},\"usage\":null},\"sequence_number\":3}";

        (List<ModelEvent> events, _) = await ReadAsync(Stream(Created, Message, Text("x"), failed, Completed(UsageJson)));

        Assert.Equal([new TextDelta("x"), new Error(errorClass, expected, Message: message)], events);
    }

    [Fact]
    public async Task An_error_event_mid_stream_is_one_error_with_its_words_and_the_request_id_its_headers_gave_and_nothing_after_it()
    {
        string body = Stream(
            Created,
            Message,
            Text("Hel"),
            """{"type":"error","code":"rate_limit_exceeded","message":"Rate limit\nreached.","param":null,"sequence_number":4}""",
            Text("lo."),
            Completed(UsageJson));
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new ChunkedStream(Encoding.UTF8.GetBytes(body), static () => 5), headers: [new("x-request-id", "req_7f3a")])));

        List<ModelEvent> events = await CollectAsync(egress);

        Assert.Equal([new TextDelta("Hel"), new Error(ErrorClass.Transient, "AG1-PRV-017", Message: "Rate limit reached.", RequestId: "req_7f3a")], events);
    }

    [Fact]
    public async Task A_stream_that_ends_before_the_answer_does_is_one_truncation_error_wherever_it_is_cut()
    {
        byte[] whole = Encoding.UTF8.GetBytes(Stream(Created, Message, Text("Hel"), Text("lo."), MessageDone, Completed(UsageJson)));
        int end = Encoding.UTF8.GetString(whole).IndexOf("event: response.completed", StringComparison.Ordinal);
        for (int cut = 0; cut <= end; cut++)
        {
            (List<ModelEvent> events, _) = await ReadAsync(Encoding.UTF8.GetString(whole[..cut]));

            Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-010"), events[^1]);
            Assert.Single(events.OfType<Error>());
            Assert.Empty(events.OfType<Stop>());
        }
    }

    [Fact]
    public async Task Events_and_items_of_kinds_not_known_are_ignored_and_counted()
    {
        string body = Stream(
            Created,
            """{"type":"response.future_event","sequence_number":1}""",
            """{"type":"response.output_item.added","output_index":0,"item":{"id":"ws_1","type":"web_search_call","status":"in_progress"},"sequence_number":2}""",
            """{"type":"response.output_item.done","output_index":0,"item":{"id":"ws_1","type":"web_search_call","status":"completed"},"sequence_number":3}""",
            """{"type":"response.output_item.added","output_index":1,"item":{"id":"msg_1","status":"in_progress","type":"message","role":"assistant","content":[]},"sequence_number":4}""",
            Text("x", index: 1),
            """{"type":"response.output_item.done","output_index":1,"item":{"id":"msg_1","status":"completed","type":"message","role":"assistant","content":[]},"sequence_number":6}""",
            Completed(UsageJson));

        (List<ModelEvent> events, int ignored) = await ReadAsync(body);

        Assert.Equal([new TextDelta("x"), new Usage(12, 3), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(2, ignored);
    }
}
