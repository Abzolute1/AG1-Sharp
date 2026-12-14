using System.Text;
using Ag1.Contracts.Model;
using Ag1.Testing.Providers;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// The OpenAI-compatible exchange's usage and timings (plan revision 63, design notes C3,
/// C4 and C7): usage from cumulative figures and both sources of cached input, reasoning inside the output, and the
/// server's own timings. Split from <see cref="StreamTests"/> for its length.
/// </summary>
public sealed class UsageStreamTests
{
    private const string Text = StreamTests.Text;
    private const string Finish = StreamTests.Finish;
    private const string Done = StreamTests.Done;

    private static Task<List<ModelEvent>> CollectAsync(ScriptedEgress egress) => StreamTests.CollectAsync(egress);

    [Fact]
    public async Task Usage_counts_every_prompt_token_takes_cached_input_from_either_source_and_emits_what_the_figures_add()
    {
        string body = Text
            + "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":2},\"timings\":{\"cache_n\":4,\"prompt_n\":6}}\n\n"
            + "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":2},\"timings\":{\"cache_n\":4}}\n\n"
            + "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"prompt_tokens_details\":{\"cached_tokens\":6}},\"timings\":{\"cache_n\":1}}\n\n"
            + "data: {\"choices\":[],\"usage\":{\"completion_tokens\":5,\"prompt_tokens_details\":null},\"timings\":null}\n\n"
            + "data: {\"choices\":[],\"timings\":{\"cache_n\":9}}\n\n"
            + Done;

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal([new TextDelta("x"), new Usage(10, 2, 4), new Usage(0, 3, 2), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(
            [new TextDelta("x"), new Usage(0, 0), new Stop(StopReason.EndTurn)],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + Finish + "data: {\"usage\":{}}\n\n" + Done))));
    }

    [Fact]
    public async Task Reasoning_is_counted_inside_the_output_whether_the_provider_counts_it_in_the_completion_or_beside_it()
    {
        // DeepSeek: total_tokens is prompt plus completion, so its reasoning is inside the completion; its cache hits are prompt_cache_hit_tokens.
        string inside = Text + Finish
            + "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":100,\"prompt_cache_hit_tokens\":60,\"prompt_cache_miss_tokens\":40,\"completion_tokens\":50,\"completion_tokens_details\":{\"reasoning_tokens\":30},\"total_tokens\":150}}\n\n"
            + Done;

        // xAI, as its documentation's example shows: total_tokens adds the reasoning to the completion, so it is outside it.
        string beside = Text + Finish
            + "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":32,\"prompt_tokens_details\":{\"cached_tokens\":16},\"completion_tokens\":9,\"completion_tokens_details\":{\"reasoning_tokens\":94},\"total_tokens\":135}}\n\n"
            + Done;

        Assert.Equal(
            [new TextDelta("x"), new Usage(100, 50, CachedInput: 60, Reasoning: 30), new Stop(StopReason.EndTurn)],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(inside))));
        Assert.Equal(
            [new TextDelta("x"), new Usage(32, 103, CachedInput: 16, Reasoning: 94), new Stop(StopReason.EndTurn)],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(beside))));
    }

    [Fact]
    public async Task The_server_s_timings_become_a_timing_each_time_they_change_in_whole_microseconds()
    {
        static string Timed(string timings, bool text = true) =>
            "data: {\"choices\":[{\"index\":0,\"delta\":{" + (text ? "\"content\":\"x\"" : string.Empty) + "},\"finish_reason\":null}],\"timings\":{" + timings + "}}\n\n";
        string body = Timed("\"prompt_n\":7252,\"prompt_ms\":18530.29,\"predicted_n\":1,\"predicted_ms\":0.0004")
            + Timed("\"prompt_n\":7252,\"prompt_ms\":18530.29,\"predicted_n\":1,\"predicted_ms\":0.0004,\"cache_n\":4")
            + Timed("\"prompt_n\":7252,\"prompt_ms\":18530.29,\"predicted_n\":285,\"predicted_ms\":6336.02,\"predicted_per_second\":44.98")
            + Finish
            + "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":7256,\"completion_tokens\":285},\"timings\":{\"cache_n\":4,\"prompt_n\":7252,\"prompt_ms\":18530.29,\"predicted_n\":285,\"predicted_ms\":6336.02}}\n\n"
            + Done;

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new TextDelta("x"), new Timing(7252, 18_530_290, 1, 0),
                new TextDelta("x"),
                new TextDelta("x"), new Timing(7252, 18_530_290, 285, 6_336_020),
                new Usage(7256, 285, 4), new Stop(StopReason.EndTurn),
            ],
            events);
        Assert.Equal(44.98, ((Timing)events[^3]).TokensPerSecond, precision: 2);
    }

    [Fact]
    public async Task Each_chunk_s_counters_become_a_timing_for_the_live_speed_reasoning_chunks_included()
    {
        // llama.cpp with timings_per_token (row D-P8-114): every chunk, reasoning or answer, carries the cumulative counters the
        // desktop's live decode speed takes its window from; none reaches the model, and the Kernel keeps only the last.
        static string Chunk(string member, int predicted, double ms) =>
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"" + member + "\":\"t\"},\"finish_reason\":null}],\"timings\":{\"cache_n\":0,\"prompt_n\":12,\"prompt_ms\":40.5,\"prompt_per_second\":296.3,"
            + FormattableString.Invariant($"\"predicted_n\":{predicted},\"predicted_ms\":{ms},\"predicted_per_second\":{predicted * 1000 / Math.Max(ms, 1)}") + "}}\n\n";
        string body = Chunk("reasoning_content", 1, 0) + Chunk("reasoning_content", 2, 24.75) + Chunk("content", 3, 50.125) + Finish + Done;

        Assert.Equal(
            [
                new ThinkingDelta("t"), new Timing(12, 40_500, 1, 0),
                new ThinkingDelta("t"), new Timing(12, 40_500, 2, 24_750),
                new TextDelta("t"), new Timing(12, 40_500, 3, 50_125),
                new Stop(StopReason.EndTurn),
            ],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body))));
    }

    [Fact]
    public async Task One_timings_on_the_last_chunk_in_Stratas_shape_becomes_one_timing_and_one_without_a_decode_time_none()
    {
        // Strata (2026-12-13): no counters while it streams, one timings per request at its end in llama.cpp's names, draft counts beside them.
        const string Strata = "\"cache_n\":96,\"prompt_n\":120,\"prompt_ms\":300.5,\"prompt_per_token_ms\":2.5,\"prompt_per_second\":399.3,\"predicted_n\":937,";
        static string Last(string predictedMs) =>
            "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":216,\"completion_tokens\":937},\"timings\":{" + Strata
            + "\"predicted_ms\":" + predictedMs + ",\"predicted_per_token_ms\":5.3,\"predicted_per_second\":187.4,\"draft_n\":400,\"draft_n_accepted\":310}}\n\n";

        Assert.Equal(
            [new TextDelta("x"), new Usage(216, 937, 96), new Timing(120, 300_500, 937, 5_000_000), new Stop(StopReason.EndTurn)],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + Last("5000.0") + Done))));
        Assert.Equal(
            [new TextDelta("x"), new Usage(216, 937, 96), new Stop(StopReason.EndTurn)],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + Last("null") + Done))));
    }

    [Theory]
    [InlineData("\"prompt_ms\":1,\"predicted_n\":2,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1,\"predicted_n\":2,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1,\"prompt_ms\":1,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1,\"prompt_ms\":1,\"predicted_n\":2")]
    [InlineData("\"prompt_n\":\"1\",\"prompt_ms\":1,\"predicted_n\":2,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1,\"prompt_ms\":-1,\"predicted_n\":2,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1,\"prompt_ms\":1,\"predicted_n\":-2,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1.5,\"prompt_ms\":1,\"predicted_n\":2,\"predicted_ms\":3")]
    [InlineData("\"prompt_n\":1,\"prompt_ms\":1,\"predicted_n\":2,\"predicted_ms\":1e300")]
    public async Task Timings_that_are_not_whole_are_left_out_and_never_cost_the_answer(string timings)
    {
        string body = "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"x\"},\"finish_reason\":null}],\"timings\":{" + timings + "}}\n\n"
            + "data: {\"choices\":[],\"timings\":[1,2]}\n\n"
            + Finish + Done;

        Assert.Equal([new TextDelta("x"), new Stop(StopReason.EndTurn)], await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body))));
    }

    [Fact]
    public async Task How_far_the_server_has_read_the_prompt_becomes_a_progress_and_one_that_does_not_add_up_is_left_out()
    {
        // llama.cpp b12242 with return_progress, as the second live campaign of 2026-12-04 read it: a role-only chunk with prompt_progress per batch.
        static string Read(string progress) =>
            "data: {\"choices\":[{\"finish_reason\":null,\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":null}}],\"object\":\"chat.completion.chunk\",\"prompt_progress\":{" + progress + "}}\n\n";
        string body = Read("\"total\":28924,\"cache\":0,\"processed\":0,\"time_ms\":0")
            + Read("\"total\":28924,\"cache\":0,\"processed\":2048,\"time_ms\":886")
            + Read("\"total\":28924,\"cache\":0,\"processed\":30000,\"time_ms\":900")
            + Read("\"total\":28924,\"processed\":4096")
            + "data: {\"choices\":[],\"prompt_progress\":[1,2]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"x\"},\"finish_reason\":null}]}\n\n"
            + Finish + Done;

        Assert.Equal(
            [new PromptProgress(0, 28_924, 0), new PromptProgress(2_048, 28_924, 0), new TextDelta("x"), new Stop(StopReason.EndTurn)],
            await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body))));
    }
}
