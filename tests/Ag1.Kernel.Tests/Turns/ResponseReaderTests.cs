using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The events plan revision 62 adds to the neutral contract (design notes C1), as the
/// reader assembles them: a signature closes its thinking block, an opaque block is kept as written, and a model switch
/// voids the reasoning, the calls and the opaque blocks before it while the text stays.
/// </summary>
public sealed class ResponseReaderTests
{
    [Fact]
    public void A_signature_closes_its_thinking_block_so_later_thinking_starts_another()
    {
        ModelResponse response = ResponseReader.Read(
        [
            new ThinkingDelta("First "), new ThinkingDelta("thought."), new ThinkingSignature("sig-a"),
            new ThinkingDelta("Second."), new ThinkingSignature("sig-b"),
            new TextDelta("Done."), new Stop(StopReason.EndTurn),
        ]);

        Assert.Equal(
            [new ThinkingBlock("First thought.", "sig-a"), new ThinkingBlock("Second.", "sig-b"), new TextBlock("Done.")],
            response.Message.Blocks);
    }

    [Fact]
    public void A_timing_leaves_the_answer_as_it_would_be_without_it_and_may_not_follow_the_stop()
    {
        // Plan revision 75, C18: the server's speed is for display only.
        ModelEvent[] plain = [new ThinkingDelta("a"), new TextDelta("Hel"), new TextDelta("lo."), new Usage(5, 2), new Stop(StopReason.EndTurn)];
        ModelEvent[] timed = [new ThinkingDelta("a"), new Timing(5, 1_000, 2, 40_000), new TextDelta("Hel"), new Timing(5, 1_000, 3, 60_000), new TextDelta("lo."), new Usage(5, 2), new Stop(StopReason.EndTurn)];

        ModelResponse without = ResponseReader.Read(plain);
        ModelResponse with = ResponseReader.Read(timed);

        Assert.Equal(without.Message.Blocks, with.Message.Blocks);
        Assert.Equal((without.Stop, without.InputTokens, without.OutputTokens), (with.Stop, with.InputTokens, with.OutputTokens));
        Assert.Throws<ProviderException>(() => ResponseReader.Read([new TextDelta("x"), new Stop(StopReason.EndTurn), new Timing(1, 1, 1, 1)]));
    }

    [Fact]
    public void A_signature_with_no_thinking_before_it_signs_a_block_of_empty_text()
    {
        ModelResponse omitted = ResponseReader.Read([new ThinkingSignature("sig-a"), new TextDelta("Done."), new Stop(StopReason.EndTurn)]);
        ModelResponse afterText = ResponseReader.Read([new TextDelta("Hm."), new ThinkingSignature("sig-b"), new Stop(StopReason.EndTurn)]);
        ModelResponse twice = ResponseReader.Read([new ThinkingDelta("a"), new ThinkingSignature("sig-c"), new ThinkingSignature("sig-d"), new Stop(StopReason.EndTurn)]);

        Assert.Equal([new ThinkingBlock(string.Empty, "sig-a"), new TextBlock("Done.")], omitted.Message.Blocks);
        Assert.Equal([new TextBlock("Hm."), new ThinkingBlock(string.Empty, "sig-b")], afterText.Message.Blocks);
        Assert.Equal([new ThinkingBlock("a", "sig-c"), new ThinkingBlock(string.Empty, "sig-d")], twice.Message.Blocks);
    }

    [Fact]
    public void An_opaque_block_is_kept_where_it_came_and_as_it_was_written()
    {
        const string Redacted = """{"type":"redacted_thinking","data":"EmwKAhgB"}""";
        ModelResponse response = ResponseReader.Read([new OpaqueContent(Redacted), new TextDelta("After."), new Stop(StopReason.EndTurn)]);

        Assert.Equal([new OpaqueBlock(Redacted), new TextBlock("After.")], response.Message.Blocks);
    }

    [Fact]
    public void A_model_switch_voids_the_reasoning_calls_and_opaque_blocks_before_it_and_keeps_the_text()
    {
        const string Switch = """{"type":"fallback","from":{"model":"a"},"to":{"model":"b"}}""";
        ModelResponse response = ResponseReader.Read(
        [
            new ThinkingDelta("Plan."), new ThinkingSignature("sig-a"),
            new TextDelta("Partial "),
            new ToolCallStart("toolu_01", "read"), new ToolCallArgsDelta("toolu_01", """{"path":"a.txt"}"""), new ToolCallEnd("toolu_01"),
            new OpaqueContent("""{"type":"redacted_thinking","data":"x"}"""),
            new OpaqueContent(Switch, Boundary: true),
            new ThinkingDelta("Again."), new ThinkingSignature("sig-b"),
            new TextDelta("answer."),
            new ToolCallStart("toolu_02", "read"), new ToolCallArgsDelta("toolu_02", """{"path":"b.txt"}"""), new ToolCallEnd("toolu_02"),
            new Stop(StopReason.ToolUse),
        ]);

        Assert.Equal(
            [
                new TextBlock("Partial "), new OpaqueBlock(Switch), new ThinkingBlock("Again.", "sig-b"), new TextBlock("answer."),
                new ToolCallBlock("toolu_02", "read", """{"path":"b.txt"}"""),
            ],
            response.Message.Blocks);
        Assert.Equal("toolu_02", Assert.Single(response.ToolCalls).Id);
    }

    [Fact]
    public void A_model_switch_inside_an_open_tool_call_is_malformed()
    {
        ProviderException refused = Assert.Throws<ProviderException>(() => ResponseReader.Read(
        [
            new ToolCallStart("toolu_01", "read"), new OpaqueContent("""{"type":"fallback"}""", Boundary: true), new ToolCallEnd("toolu_01"),
            new Stop(StopReason.ToolUse),
        ]));

        Assert.Equal(ErrorCodes.ProviderResponseMalformed, refused.Code);
    }

    [Fact]
    public void Usage_increments_add_up_and_the_cached_part_does_not_count_twice()
    {
        ModelResponse response = ResponseReader.Read([new Usage(2_048, 0, CachedInput: 1_800), new TextDelta("x"), new Usage(0, 15), new Stop(StopReason.EndTurn)]);

        Assert.Equal((2_048, 15), (response.InputTokens, response.OutputTokens));
    }
}
