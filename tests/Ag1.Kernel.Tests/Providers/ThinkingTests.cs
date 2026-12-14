using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Providers.Anthropic;
using Ag1.Testing.Providers;

namespace Ag1.Kernel.Tests.Providers;

/// <summary>
/// Thinking preservation (design spec AC-5.06; plan revision 62, design notes C1 to C3):
/// a thinking block and its signature, and a block the contract does not model, go from the stream through the stored
/// form into the next request byte for byte; across a model switch only what the vendor's rule keeps goes back.
/// </summary>
public sealed class ThinkingTests
{
    private const string LongSignature = "EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("thinking-then-text", """{"type":"thinking","thinking":"Look at the file first.","signature":"EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds"}""")]
    [InlineData("thinking-then-tool", """{"type":"thinking","thinking":"Read it.","signature":"sig-0001"}""")]
    [InlineData("thinking-omitted", """{"type":"thinking","thinking":"","signature":"sig-omitted"}""")]
    [InlineData("unknown-block-type", """{"type":"redacted_thinking","data":"EmwKAhgB"}""")]
    public async Task A_block_goes_from_the_stream_through_its_stored_form_into_the_next_request_byte_for_byte(string fixture, string block)
    {
        List<ModelEvent> events = await AnthropicBench.EventsAsync(fixture, Ct);

        // Stored as the journal stores a response, read back, assembled, stored as a form, read back, sent.
        IReadOnlyList<ModelEvent> stored = ModelCodec.DecodeEvents(ModelCodec.EncodeEvents(events));
        AssistantMessage answer = ResponseReader.Read(stored).Message;
        var form = (AssistantMessage)ModelCodec.DecodeMessage(ModelCodec.EncodeMessage(answer));
        ModelMessage[] next = [new UserMessage("Go."), form, .. Results(form), new UserMessage("tail")];
        string body = Encoding.UTF8.GetString(AnthropicRequest.Body(new ModelRequest("s", next, [], 100, ModelEffort.None), ProviderProfile.AnthropicDefault));

        Assert.Equal(events, stored);
        Assert.Equal(answer.Blocks, form.Blocks);
        Assert.Contains(block, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Across_a_model_switch_only_the_text_before_it_the_switch_and_what_follows_go_back()
    {
        AssistantMessage answer = ResponseReader.Read(await AnthropicBench.EventsAsync("fallback-mid-stream", Ct)).Message;
        string body = Encoding.UTF8.GetString(AnthropicRequest.Body(new ModelRequest("s", [new UserMessage("Go."), answer, new UserMessage("tail")], [], 100, ModelEffort.None), ProviderProfile.AnthropicDefault));

        Assert.Equal([typeof(OpaqueBlock), typeof(TextBlock)], answer.Blocks.Select(static block => block.GetType()));
        Assert.Contains("""{"type":"fallback","from":{"model":"claude-opus-5-5"},"to":{"model":"claude-opus-5"}}""", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Plan.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("toolu_01", body, StringComparison.Ordinal);
        Assert.Contains("Answer.", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_a_session_the_answer_s_thinking_and_signature_are_in_the_next_request_as_they_came()
    {
        (KernelBench bench, ScriptedEgress egress) = await AnthropicBench.CreateAsync("thinking-then-tool", "thinking-then-text");
        await using (bench)
        {
            bench.Tools.Files["a.txt"] = "alpha\n";
            SessionActor session = await bench.StartSessionAsync();

            TurnResult result = await session.PromptAsync("Read a.txt.", Ct);

            Assert.True(result.Error is null, $"the turn failed with {result.Error}");
            Assert.Equal((TurnOutcome.EndTurn, 2), (result.Outcome, result.Requests));
            string second = Encoding.UTF8.GetString(egress.Sent[1].Body!.Value.Span);
            Assert.Contains("""{"type":"thinking","thinking":"Read it.","signature":"sig-0001"},{"type":"tool_use","id":"toolu_01","name":"read","input":{"path":"a.txt"}""", second, StringComparison.Ordinal);
            Assert.DoesNotContain(LongSignature, second, StringComparison.Ordinal);
        }
    }

    /// <summary>A result for each call of <paramref name="answer"/>, so the request is one the API takes.</summary>
    private static IEnumerable<ModelMessage> Results(AssistantMessage answer) =>
        answer.Blocks.OfType<ToolCallBlock>().Select(static call => new ToolResultMessage(call.Id, "ok", IsError: false));
}
