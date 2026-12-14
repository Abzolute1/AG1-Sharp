using System.Text;
using System.Text.Json;
using Ag1.LiveSmoke;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// What the live smoke gate records of each request (design spec §10.5): request id, model, stop reason, usage, time to first
/// token and every transformation or member it does not know; never the conversation's text.
/// </summary>
public sealed class TranscriptTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_response_is_recorded_by_its_metadata_and_never_by_its_text()
    {
        Exchange exchange = ContinuityVerdictTests.Read(LiveFixtures.Say(1, "the secret words of the answer", new LiveFixtures.Counts(12, 34, 56, 78)), 1, thinkingSent: 0);

        string line = Transcript.Format(new TranscriptLine("request", Request: exchange));

        using JsonDocument document = JsonDocument.Parse(line);
        JsonElement request = document.RootElement.GetProperty("request");
        Assert.Equal("request", document.RootElement.GetProperty("kind").GetString());
        Assert.Equal(("req_offline_01", "msg_offline_1", LiveFixtures.Model, "end_turn"), (request.GetProperty("requestId").GetString(), request.GetProperty("messageId").GetString(), request.GetProperty("responseModel").GetString(), request.GetProperty("stopReason").GetString()));
        JsonElement usage = request.GetProperty("usage");
        Assert.Equal((12L, 78L, 34L, 56L, 34L), (usage.GetProperty("input").GetInt64(), usage.GetProperty("output").GetInt64(), usage.GetProperty("cacheCreation").GetInt64(), usage.GetProperty("cacheRead").GetInt64(), usage.GetProperty("ephemeral5m").GetInt64()));
        Assert.True(request.GetProperty("transformationsReported").GetBoolean());
        Assert.Equal(["thinking", "text"], request.GetProperty("blockTypes").EnumerateArray().Select(static type => type.GetString()), StringComparer.Ordinal);
        Assert.Equal(1, request.GetProperty("firstTokenMs").GetDouble());
        Assert.DoesNotContain("secret words", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Planning step", line, StringComparison.Ordinal);
        Assert.DoesNotContain("sig-offline", line, StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_gate_does_not_know_is_kept_as_the_response_gave_it()
    {
        var exchange = new Exchange { Index = 1 };
        var reader = new SseMetaReader(exchange, stream: true, static () => 5, onFirstDelta: null);

        reader.Feed(Encoding.UTF8.GetBytes(string.Concat(
            "event: message_start\r\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"m\",\"model\":\"claude-sonnet-5-5\",\"usage\":{\"input_tokens\":1,\"output_tokens\":1,\"service_tier\":\"standard\"},\"warnings\":[\"w\"]}}\r\n\r\n",
            "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"fallback\",\"model\":\"other\"}}\n\n",
            "event: brand_new\ndata: {\"type\":\"brand_new\",\"x\":1}\n\n",
            "data: not json\n\n")));

        Assert.Contains("message.warnings=[\"w\"]", exchange.Unrecognized, StringComparer.Ordinal);
        Assert.Contains(exchange.Unrecognized, static note => note.StartsWith("content_block {\"type\":\"fallback\"", StringComparison.Ordinal));
        Assert.Contains(exchange.Unrecognized, static note => note.StartsWith("event brand_new", StringComparison.Ordinal));
        Assert.Contains("unparsable data of event ?", exchange.Unrecognized, StringComparer.Ordinal);
        Assert.Equal(["service_tier=\"standard\""], exchange.UsageOther, StringComparer.Ordinal);
    }

    [Fact]
    public void An_error_body_gives_its_type_words_and_request_id()
    {
        Exchange exchange = ContinuityVerdictTests.Read(LiveFixtures.Invalid(5, "max_tokens: must be at least 1"), 5, thinkingSent: 0);

        Assert.Equal(("invalid_request_error", "max_tokens: must be at least 1", "req_offline_05", null), (exchange.ErrorType, exchange.ErrorMessage, exchange.RequestId, exchange.Usage));
    }

    [Fact]
    public void The_first_token_is_signalled_once()
    {
        int signalled = 0;
        var exchange = new Exchange { Index = 1 };
        var reader = new SseMetaReader(exchange, stream: true, static () => 42, () => signalled++);
        byte[] delta = "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"x\"}}\n\n"u8.ToArray();

        reader.Feed(delta);
        reader.Feed(delta);

        Assert.Equal((1, 42.0), (signalled, exchange.FirstTokenMs!.Value));
    }

    [Fact]
    public async Task Each_line_is_written_and_flushed_as_it_happens()
    {
        string folder = TestManifest.CreateFolder("ag1s-live-transcript-");
        try
        {
            string path = Path.Combine(folder, "transcript.jsonl");
            using (var transcript = new Transcript(path))
            {
                Exchange first = transcript.Begin(new GateStage("a", "a"));
                transcript.Close(first);
                Assert.Single(await ReadSharedAsync(path));
                transcript.Write(new TranscriptLine("scenario", Scenario: new ScenarioResult("a", "one plain turn", Verdict.Pass, [], ["#1"])));
                Assert.Equal(1, first.Index);
            }

            string[] lines = await ReadSharedAsync(path);
            Assert.Equal(2, lines.Length);
            Assert.Contains("\"verdict\":\"Pass\"", lines[1], StringComparison.Ordinal);
            Assert.Throws<IOException>(() => new Transcript(path).Dispose());
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }

    private static async Task<string[]> ReadSharedAsync(string path)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var text = new StreamReader(file);
        return [.. (await text.ReadToEndAsync(Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries)];
    }
}
