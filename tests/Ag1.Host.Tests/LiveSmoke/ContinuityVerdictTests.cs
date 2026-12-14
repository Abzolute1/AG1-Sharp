using Ag1.LiveSmoke;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// Scenario c's verdict on canned responses, each read through the gate's own reader in 7-byte chunks: a loop whose requests read
/// the cached prefix and report no transformation passes; one that reports a dropped thinking block, one that reads less than the
/// prefix, and one with the diagnosis header fail; one without <c>input_transformations</c> or without a replayed thinking block is
/// not observable.
/// </summary>
public sealed class ContinuityVerdictTests
{
    private const string Dropped = """[{"type":"thinking_dropped","path":"messages.1.content.0","reason":"prefix_binding_mismatch"}]""";

    [Fact]
    public void A_loop_that_reads_its_prefix_and_drops_nothing_passes()
    {
        (List<string> fails, List<string> unseen, List<string> evidence) = ContinuityVerdict.Judge(Loop());

        Assert.Empty(fails);
        Assert.Empty(unseen);
        Assert.Equal(3, evidence.Count);
        Assert.Contains("cache_read 9000", evidence[1], StringComparison.Ordinal);
        Assert.Contains("input_transformations []", evidence[1], StringComparison.Ordinal);
        Assert.Equal(Verdict.Pass, Scenarios.Continuity(Loop()).Verdict);
    }

    [Fact]
    public void A_dropped_thinking_block_fails_and_names_its_path()
    {
        Exchange[] loop = Loop(third: _ => LiveFixtures.Say(3, "done", new LiveFixtures.Counts(100, 700, 9_800), Dropped));

        ScenarioResult result = Scenarios.Continuity(loop);

        Assert.Equal(Verdict.Fail, result.Verdict);
        Assert.Contains(result.Reasons, static reason => reason.Contains("thinking_dropped at messages.1.content.0 (prefix_binding_mismatch)", StringComparison.Ordinal));
    }

    [Fact]
    public void A_block_that_failed_its_check_and_still_reached_the_model_fails_too_and_an_unknown_entry_does_not()
    {
        Exchange[] allowed = Loop(third: _ => LiveFixtures.Say(3, "done", new LiveFixtures.Counts(100, 700, 9_800), """[{"type":"thinking_mismatch_allowed","path":"messages.1.content.0","reason":"prefix_binding_mismatch"}]"""));
        Exchange[] unknown = Loop(third: _ => LiveFixtures.Say(3, "done", new LiveFixtures.Counts(100, 700, 9_800), """[{"type":"something_new","reason":"later"}]"""));

        Assert.Equal(Verdict.Fail, Scenarios.Continuity(allowed).Verdict);
        Assert.Equal(Verdict.Pass, Scenarios.Continuity(unknown).Verdict);
        Assert.Contains(unknown[2].Transformations, static entry => string.Equals(entry.Type, "something_new", StringComparison.Ordinal));
    }

    [Fact]
    public void Reading_less_than_the_cached_prefix_fails()
    {
        Exchange[] loop = Loop(second: _ => LiveFixtures.Call(2, "call_2", "grep", "{}", new LiveFixtures.Counts(4_000, 5_000, 5_000)));

        ScenarioResult result = Scenarios.Continuity(loop);

        Assert.Equal(Verdict.Fail, result.Verdict);
        Assert.Contains(result.Reasons, static reason => reason.Contains("read 5000 tokens from the cache, less than the 9000", StringComparison.Ordinal));
    }

    [Fact]
    public void The_diagnosis_header_fails()
    {
        Exchange[] loop = Loop();
        loop[2].DiagnosisHeader = "pattern=first_message_rewritten";

        Assert.Equal(Verdict.Fail, Scenarios.Continuity(loop).Verdict);
    }

    [Fact]
    public void Without_input_transformations_the_check_is_not_observable()
    {
        Exchange[] loop = Loop(second: _ => LiveFixtures.Call(2, "call_2", "grep", "{}", new LiveFixtures.Counts(100, 800, 9_000), transformations: null));

        ScenarioResult result = Scenarios.Continuity(loop);

        Assert.Equal(Verdict.NotObservable, result.Verdict);
        Assert.Contains(result.Reasons, static reason => reason.Contains("no input_transformations", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_replayed_thinking_block_continuity_of_thinking_is_not_observable()
    {
        Exchange[] loop = Loop();
        loop[1].ThinkingBlocksSent = 0;
        loop[2].ThinkingBlocksSent = 0;

        ScenarioResult result = Scenarios.Continuity(loop);

        Assert.Equal(Verdict.NotObservable, result.Verdict);
        Assert.Contains(result.Reasons, static reason => reason.Contains("replayed a thinking block", StringComparison.Ordinal));
    }

    [Fact]
    public void Transformations_reported_on_message_delta_are_read_as_well()
    {
        var exchange = new Exchange { Index = 1 };
        var reader = new SseMetaReader(exchange, stream: true, static () => 0, onFirstDelta: null);

        reader.Feed("event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":7},\"input_transformations\":[]}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n"u8);

        Assert.True(exchange.TransformationsReported);
        Assert.Equal(("end_turn", true, 7L), (exchange.StopReason, exchange.Completed, exchange.Usage!.Output));
    }

    /// <summary>Three requests of one loop: a call, a call, an answer, the later two replaying thinking; any of them may be replaced.</summary>
    private static Exchange[] Loop(Func<string, FixtureAnswer>? second = null, Func<string, FixtureAnswer>? third = null)
    {
        FixtureAnswer[] answers =
        [
            LiveFixtures.Call(1, "call_1", "read", """{"path":"notes.txt"}""", new LiveFixtures.Counts(4_000, 3_000, 6_000)),
            second?.Invoke("[]") ?? LiveFixtures.Call(2, "call_2", "grep", """{"pattern":"colour"}""", new LiveFixtures.Counts(100, 800, 9_000)),
            third?.Invoke("[]") ?? LiveFixtures.Say(3, "done", new LiveFixtures.Counts(100, 700, 9_800)),
        ];
        return [.. answers.Select((answer, index) => Read(answer, index + 1, thinkingSent: index))];
    }

    /// <summary>An answer read through the gate's reader as it would arrive, in 7-byte chunks.</summary>
    internal static Exchange Read(FixtureAnswer answer, int index, int thinkingSent)
    {
        var exchange = new Exchange { Index = index, Status = answer.Status, ThinkingBlocksSent = thinkingSent, RequestId = LiveFixtures.RequestId(index), Prefix = index == 1 ? null : PrefixCheck.Stable };
        var reader = new SseMetaReader(exchange, answer.Status == 200, static () => 1, onFirstDelta: null);
        byte[] body = [.. answer.Chunks.SelectMany(static chunk => chunk)];
        for (int at = 0; at < body.Length; at += 7)
        {
            reader.Feed(body.AsSpan(at, Math.Min(7, body.Length - at)));
        }

        reader.Finish();
        return exchange;
    }
}
