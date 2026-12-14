using System.Net;
using System.Net.Sockets;
using System.Text;
using Ag1.Domain.Providers;
using Ag1.Testing.Providers;

namespace Ag1.Providers.Tests.EndToEnd;

/// <summary>
/// The end-to-end fixtures' replay (plan revision 68, design notes C5): the placeholder is
/// filled with the receipt ids the request names, in the order of their first appearance and escaped for the JSON string
/// it is in; the responder answers a tokenizer request with 404, each model request with the next committed stream, and
/// one past the last with a 500 that says so; the fixture server answers what its responder makes of a request, and a
/// 500 when the responder throws.
/// </summary>
public sealed class EndToEndFixturesTests
{
    private const string First = "vrf_0123456789abcdef0123456789abcdef";
    private const string Second = "vrf_fedcba9876543210fedcba9876543210";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_placeholder_is_filled_with_the_ids_the_request_names_in_order_of_first_appearance()
    {
        FixtureRequest request = Post("/v1/messages", $"{{\"a\":\"{Second} then {First}, {Second} again, vrf_short and dsc_0123456789abcdef0123456789abcdef\"}}");

        string filled = EndToEndFixtures.Fill("[" + EndToEndFixtures.Receipts + "]", request);

        Assert.Equal([Second, First], EndToEndFixtures.ReceiptIds(request));
        Assert.Equal($"[\\\"{Second}\\\",\\\"{First}\\\"]", filled);
    }

    [Fact]
    public void A_request_that_names_no_receipt_fills_the_placeholder_with_nothing()
    {
        Assert.Equal("[]", EndToEndFixtures.Fill("[" + EndToEndFixtures.Receipts + "]", Post("/v1/messages", "{}")));
    }

    [Fact]
    public void The_responder_answers_the_tokenizer_with_404_then_each_stream_in_order_then_a_500()
    {
        IReadOnlyList<string> streams = EndToEndFixtures.Read(ProviderProtocol.OpenAiCompat, "first-turn");
        Func<FixtureRequest, FixtureAnswer> respond = EndToEndFixtures.Responder(ProviderProtocol.OpenAiCompat, "first-turn");

        FixtureAnswer tokens = respond(Post("/tokenize", "{\"content\":\"x\"}"));
        FixtureAnswer[] answers = [.. streams.Select(_ => respond(Post("/v1/chat/completions", "{}")))];
        FixtureAnswer past = respond(Post("/v1/chat/completions", "{}"));

        Assert.Equal(404, tokens.Status);
        Assert.Equal(streams, answers.Select(static answer => Encoding.UTF8.GetString([.. answer.Chunks.SelectMany(static chunk => chunk)])), StringComparer.Ordinal);
        Assert.All(answers, static answer => Assert.Equal(200, answer.Status));
        Assert.Equal(500, past.Status);
        Assert.Contains($"has {streams.Count} answers", Encoding.UTF8.GetString(past.Chunks[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_with_no_fixtures_has_no_responder()
    {
        Assert.Throws<InvalidOperationException>(() => EndToEndFixtures.Responder(ProviderProtocol.Anthropic, "no-such-scenario"));
    }

    [Fact]
    public async Task The_fixture_server_answers_what_its_responder_makes_of_each_request_and_a_500_when_it_throws()
    {
        await using var server = new FixtureServer();
        server.Respond(static request => string.Equals(request.Target, "/fails", StringComparison.Ordinal)
            ? throw new InvalidOperationException("no answer here")
            : FixtureAnswer.Text(200, "you asked for " + request.Target));

        string echoed = await GetAsync(server, "/echo");
        string failed = await GetAsync(server, "/fails");

        Assert.StartsWith("HTTP/1.1 200 ", echoed, StringComparison.Ordinal);
        Assert.EndsWith("you asked for /echo", echoed, StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 500 ", failed, StringComparison.Ordinal);
        Assert.Contains("no answer here", failed, StringComparison.Ordinal);
        Assert.Equal(["/echo", "/fails"], server.Requests.Select(static request => request.Target), StringComparer.Ordinal);
    }

    private static FixtureRequest Post(string target, string body) => new("POST", target, [], Encoding.UTF8.GetBytes(body));

    private static async Task<string> GetAsync(FixtureServer server, string target)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, Ct);
        await using NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {target} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"), Ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(Ct);
    }
}
