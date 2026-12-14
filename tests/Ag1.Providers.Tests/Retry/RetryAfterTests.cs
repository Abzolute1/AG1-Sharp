using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.Retry;

/// <summary>
/// A failed response's <c>Retry-After</c> reaches the response's one <see cref="Error"/> in both adapters (plan revision
/// 64, design notes C2), and the stored form of an error without it keeps its bytes.
/// </summary>
public sealed class RetryAfterTests
{
    private const string AnthropicBusy = """{"type":"error","error":{"type":"rate_limit_error","message":"Slow down."}}""";
    private const string OpenAiBusy = """{"error":{"message":"Rate limit reached.","type":"requests"}}""";

    private static readonly ModelRequest Request = new("s", [new UserMessage("tail")], [], 1_000, ModelEffort.None);
    private static readonly DateTimeOffset Now = new(2026, 11, 21, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string?, int?> Answers => new()
    {
        { "anthropic", "7", 7_000 },
        { "openai", "7", 7_000 },
        { "anthropic", "Sat, 21 Nov 2026 00:00:42 GMT", 42_000 },
        { "openai", "Sat, 21 Nov 2026 00:00:42 GMT", 42_000 },
        { "anthropic", "3600", 3_600_000 },
        { "openai", "3600", 3_600_000 },
        { "anthropic", "soon", null },
        { "openai", "soon", null },
        { "anthropic", null, null },
        { "openai", null, null },
    };

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task A_refused_requests_retry_after_is_carried_by_its_error_as_milliseconds_even_beyond_what_is_honoured(string protocol, string? header, int? expected)
    {
        List<ModelEvent> events = await CollectAsync(protocol, Refusing(429, protocol, header));

        // The provider's words ride along (audit 2026-12-02, P3); the wait is what this test is about.
        Error error = Assert.IsType<Error>(Assert.Single(events));
        Assert.Equal(new Error(ErrorClass.Transient, "AG1-PRV-017", expected), error with { Message = null });
    }

    [Theory]
    [InlineData("anthropic")]
    [InlineData("openai")]
    public async Task An_error_of_another_class_keeps_its_retry_after_for_the_policy_to_ignore(string protocol)
    {
        List<ModelEvent> events = await CollectAsync(protocol, Refusing(400, protocol, "5", body: """{"error":{"type":"invalid_request_error","message":"no"}}"""));

        Assert.Equal(5_000, Assert.IsType<Error>(Assert.Single(events)).RetryAfterMs);
    }

    [Fact]
    public async Task An_error_in_the_stream_has_no_retry_after_even_when_the_response_carried_one()
    {
        byte[] body = Encoding.UTF8.GetBytes("data: {\"error\":{\"message\":\"The server is busy.\",\"type\":\"server_error\"}}\n\n");
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream(body), 200, "text/event-stream", new KeyValuePair<string, string>("retry-after", "9"))));

        Assert.Equal([new Error(ErrorClass.Transient, "AG1-PRV-017", Message: "The server is busy.")], await CollectAsync("openai", egress));
    }

    [Fact]
    public void An_error_is_stored_as_before_and_its_wait_only_when_there_is_one()
    {
        Assert.Equal(
            """[{"event":"error","class":"Transient","code":"AG1-PRV-017"}]""",
            Encoding.UTF8.GetString(ModelCodec.EncodeEvents([new Error(ErrorClass.Transient, "AG1-PRV-017")])));
        Assert.Equal(
            """[{"event":"error","class":"Transient","code":"AG1-PRV-017","retryAfterMs":7000}]""",
            Encoding.UTF8.GetString(ModelCodec.EncodeEvents([new Error(ErrorClass.Transient, "AG1-PRV-017", 7_000)])));
        Assert.Equal(
            [new Error(ErrorClass.Transient, "AG1-PRV-017", 7_000)],
            ModelCodec.DecodeEvents("""[{"event":"error","class":"Transient","code":"AG1-PRV-017","retryAfterMs":7000}]"""u8));

        // The provider's words and the request id (P3) are written only when there are some, so the forms above keep their bytes.
        Assert.Equal(
            """[{"event":"error","class":"External","code":"AG1-PRV-020","message":"Bad key.","requestId":"req_1"}]""",
            Encoding.UTF8.GetString(ModelCodec.EncodeEvents([new Error(ErrorClass.External, "AG1-PRV-020", Message: "Bad key.", RequestId: "req_1")])));
        Assert.Equal(
            [new Error(ErrorClass.External, "AG1-PRV-020", Message: "Bad key.", RequestId: "req_1")],
            ModelCodec.DecodeEvents("""[{"event":"error","class":"External","code":"AG1-PRV-020","message":"Bad key.","requestId":"req_1"}]"""u8));
    }

    private static bool IsAnthropic(string protocol) => string.Equals(protocol, "anthropic", StringComparison.Ordinal);

    private static ScriptedEgress Refusing(int status, string protocol, string? retryAfter, string? body = null)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body ?? (IsAnthropic(protocol) ? AnthropicBusy : OpenAiBusy));
        KeyValuePair<string, string>[] headers = retryAfter is null ? [] : [new("retry-after", retryAfter)];
        return new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream(bytes), status, "application/json", headers)));
    }

    private static async Task<List<ModelEvent>> CollectAsync(string protocol, ScriptedEgress egress)
    {
        var time = new FakeTimeProvider(Now);
        IModelProvider<ModelRequest, ModelEvent> provider = IsAnthropic(protocol) ? new AnthropicProvider(egress, time) : new OpenAiCompatProvider(egress, time);
        ProviderProfile profile = IsAnthropic(protocol) ? ProviderProfile.AnthropicDefault : ProviderProfile.LocalDefault;
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, profile, Ct))
        {
            // The digest of the body that left comes first; what is asserted here is the answer (V15).
            if (one is not RequestSent)
            {
                events.Add(one);
            }
        }

        return events;
    }
}
