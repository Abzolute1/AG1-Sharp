using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Testing.Models;

namespace Ag1.Contracts.Tests.Model;

/// <summary>design spec P3.4 contract 9: transcript format v1 and the model that plays it.</summary>
public sealed class TranscriptTests
{
    private const string Header = """{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""";

    private static readonly ModelRequest Request = new("system", [new UserMessage("hello")], [], MaxOutputTokens: 1_024, ModelEffort.Low);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_transcript_is_a_header_line_and_one_answer_per_request()
    {
        string digest = ModelCodec.RequestDigest(Request).ToString();
        string text = Header + "\r\n"
            + "{ \"expectRequestDigest\": \"" + digest + "\", \"respond\": [ {\"event\":\"text-delta\",\"text\":\"hi\"}, {\"event\":\"stop\",\"reason\":\"EndTurn\"} ] }\n"
            + "{ \"expectRequestDigest\": null, \"respond\": [] }\n\n";

        Transcript transcript = Transcript.Parse(text);

        Assert.Equal(7, transcript.Seed);
        Assert.Equal(2, transcript.Entries.Count);
        Assert.Equal(ModelCodec.RequestDigest(Request), transcript.Entries[0].ExpectRequestDigest);
        Assert.Equal([new TextDelta("hi"), new Stop(StopReason.EndTurn)], transcript.Entries[0].Respond);
        Assert.Null(transcript.Entries[1].ExpectRequestDigest);
        Assert.Empty(transcript.Entries[1].Respond);
    }

    [Fact]
    public void A_transcript_is_written_back_in_a_form_that_parses_to_the_same_transcript()
    {
        var transcript = new Transcript(42, [new TranscriptEntry(Sha256Digest.Compute("r"u8), ModelScript.Call(("c1", "read", """{"path":"a.txt"}"""))), new TranscriptEntry(null, ModelScript.Say("done"))]);

        string text = transcript.Format();
        Transcript again = Transcript.Parse(text);

        Assert.StartsWith("{\"format\":\"ag1s-transcript\",\"version\":1,\"seed\":42}\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.Equal(3, text.Count(static c => c == '\n'));
        Assert.Equal(42, again.Seed);
        Assert.Equal(transcript.Entries.Select(static e => e.ExpectRequestDigest), again.Entries.Select(static e => e.ExpectRequestDigest));
        Assert.Equal(transcript.Entries[0].Respond, again.Entries[0].Respond);
        Assert.Equal(transcript.Entries[1].Respond, again.Entries[1].Respond);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{ "format": "other", "version": 1, "seed": 7 }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 2, "seed": 7 }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1 }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7, "note": "x" }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n" + """{ "respond": [] }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n" + """{ "expectRequestDigest": "abc", "respond": [] }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n" + """{ "expectRequestDigest": null, "respond": [ {"event":"telepathy"} ] }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n" + """{ "expectRequestDigest": null, "respond": [ {"text":"no kind"} ] }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n" + """{ "expectRequestDigest": null, "respond": [ null ] }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n\n" + """{ "expectRequestDigest": null, "respond": [] }""")]
    [InlineData("""{ "format": "ag1s-transcript", "version": 1, "seed": 7 }""" + "\n" + "null")]
    public void Text_that_is_not_a_version_1_transcript_is_refused(string text)
    {
        ProviderException error = Assert.Throws<ProviderException>(() => Transcript.Parse(text));

        Assert.Equal(ErrorCodes.TranscriptMalformed, error.Code);
    }

    [Fact]
    public async Task The_nth_request_gets_the_nth_response_and_one_too_many_is_an_error()
    {
        var provider = new TranscriptModelProvider(new Transcript(1, [new TranscriptEntry(null, ModelScript.Say("one")), new TranscriptEntry(null, ModelScript.Say("two"))]), strict: true);

        List<ModelEvent> first = await provider.StreamAsync(Request, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);
        List<ModelEvent> second = await provider.StreamAsync(Request, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);

        Assert.Equal(new TextDelta("one"), first[0]);
        Assert.Equal(new TextDelta("two"), second[0]);
        Assert.Equal(2, provider.RequestsServed);
        ProviderException exhausted = Assert.Throws<ProviderException>(() => provider.StreamAsync(Request, ProviderProfile.LocalDefault, Ct));
        Assert.Equal(ErrorCodes.TranscriptExhausted, exhausted.Code);
    }

    [Fact]
    public async Task In_strict_mode_a_request_with_another_digest_is_refused_with_its_canonical_description()
    {
        Sha256Digest recorded = ModelCodec.RequestDigest(Request);
        var transcript = new Transcript(1, [new TranscriptEntry(recorded, ModelScript.Say("ok")), new TranscriptEntry(recorded, ModelScript.Say("ok"))]);
        var strict = new TranscriptModelProvider(transcript, strict: true);
        var lenient = new TranscriptModelProvider(transcript, strict: false);
        ModelRequest drifted = Request with { System = "another system prompt" };

        Assert.NotEmpty(await strict.StreamAsync(Request, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));
        TranscriptMismatchException mismatch = Assert.Throws<TranscriptMismatchException>(() => strict.StreamAsync(drifted, ProviderProfile.LocalDefault, Ct));
        Assert.NotEmpty(await lenient.StreamAsync(drifted, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct));

        Assert.Equal((2, recorded, ModelCodec.RequestDigest(drifted)), (mismatch.Request, mismatch.Expected, mismatch.Actual));
        Assert.Equal(ErrorCodes.TranscriptMismatch, mismatch.Code);
        Assert.Equal(ModelCodec.Describe(drifted), mismatch.ActualDescription);
        Assert.Contains(recorded.ToString(), mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("message 0 ", mismatch.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_description_of_a_request_shows_where_two_requests_differ()
    {
        ModelRequest longer = Request with { Messages = [new UserMessage("hello"), new AssistantMessage([new TextBlock("hi")])] };

        string[] before = ModelCodec.Describe(Request).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string[] after = ModelCodec.Describe(longer).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, before.Length);
        Assert.Equal(3, after.Length);
        Assert.NotEqual(before[0], after[0], StringComparer.Ordinal);
        Assert.Equal(before[1], after[1]);
        Assert.Contains("\"role\":\"assistant\"", after[2], StringComparison.Ordinal);
        Assert.Equal(ModelCodec.Describe(Request), ModelCodec.Describe(Request with { }));
    }

    [Fact]
    public async Task The_fake_model_remembers_its_requests_and_records_their_digests()
    {
        FakeModelProvider model = FakeModelProvider.Answering(ModelScript.Call(("c1", "ls", "{}")), ModelScript.Say("done"));

        List<ModelEvent> first = await model.StreamAsync(Request, ProviderProfile.LocalDefault, Ct).ToListAsync(Ct);
        Transcript recorded = model.Recorded();

        Assert.Equal([Request], model.Requests);
        Assert.Equal("{}", string.Concat(first.OfType<ToolCallArgsDelta>().Select(static delta => delta.Delta)));
        Assert.Equal(JsonValueKind.Object, JsonDocument.Parse(string.Concat(first.OfType<ToolCallArgsDelta>().Select(static delta => delta.Delta))).RootElement.ValueKind);
        Assert.Equal(ModelCodec.RequestDigest(Request), recorded.Entries[0].ExpectRequestDigest);
        Assert.Null(recorded.Entries[1].ExpectRequestDigest);
        Assert.Equal(new Stop(StopReason.MaxTokens), Assert.Single(ModelScript.End(StopReason.MaxTokens)));
        Assert.Equal(2, ModelScript.End(StopReason.Refusal, "no").Count);
    }
}
