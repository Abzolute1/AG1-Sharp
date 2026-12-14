using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;

namespace Ag1.Kernel.Tests.Providers;

/// <summary>
/// Reasoning on the OpenAI-compatible protocol (design spec §7.12.6 rule 4; plan revision 63,
/// design notes C2 and C3): a local server's <c>reasoning_content</c> is kept in the answer's
/// stored form, and never sent back; the calls and results around it go back as the protocol has them.
/// </summary>
public sealed class ReasoningTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reasoning_is_stored_with_the_answer_and_survives_its_stored_form()
    {
        List<ModelEvent> events = await OpenAiBench.EventsAsync("reasoning-tool-local", Ct);

        IReadOnlyList<ModelEvent> stored = ModelCodec.DecodeEvents(ModelCodec.EncodeEvents(events));
        ModelResponse response = ResponseReader.Read(stored);
        var form = (AssistantMessage)ModelCodec.DecodeMessage(ModelCodec.EncodeMessage(response.Message));

        Assert.Equal(events, stored);
        Assert.Equal([new ThinkingBlock("Read the file."), new ToolCallBlock("call_7", "read", """{"path":"a.txt"}""")], form.Blocks);
        Assert.Equal((StopReason.ToolUse, 900, 30), (response.Stop, response.InputTokens, response.OutputTokens));
    }

    [Fact]
    public async Task In_a_local_session_the_reasoning_is_never_in_the_next_request_and_the_call_and_its_result_are()
    {
        (KernelBench bench, ScriptedEgress egress) = await OpenAiBench.CreateAsync("reasoning-tool-local", "reasoning-then-text");
        await using (bench)
        {
            bench.Tools.Files["a.txt"] = "alpha\n";
            SessionActor session = await bench.StartSessionAsync();

            TurnResult result = await session.PromptAsync("Read a.txt.", Ct);

            Assert.True(result.Error is null, $"the turn failed with {result.Error}");
            Assert.Equal((TurnOutcome.EndTurn, 2, "Answer."), (result.Outcome, result.Requests, result.FinalText));
            Assert.Single(bench.Tools.ToolCalls);
            string second = Encoding.UTF8.GetString(egress.Sent[1].Body!.Value.Span);
            Assert.DoesNotContain("Read the file.", second, StringComparison.Ordinal);
            Assert.DoesNotContain("reasoning", second, StringComparison.Ordinal);
            Assert.Contains("""{"role":"assistant","content":null,"tool_calls":[{"id":"call_7","type":"function","function":{"name":"read","arguments":"{\u0022path\u0022:\u0022a.txt\u0022}"}}]}""", second, StringComparison.Ordinal);
            Assert.Contains("\"role\":\"tool\",\"tool_call_id\":\"call_7\"", second, StringComparison.Ordinal);
            Assert.All(egress.Sent, static sent =>
            {
                using JsonDocument body = JsonDocument.Parse(sent.Body!.Value);
                Assert.True(body.RootElement.GetProperty("cache_prompt").GetBoolean());
                Assert.Equal("http://127.0.0.1:8080/v1/chat/completions", sent.Uri.AbsoluteUri);
                Assert.Empty(sent.SecretHeaders);
            });
        }
    }

    [Fact]
    public async Task Reasoning_from_a_local_stream_is_not_sent_to_the_anthropic_protocol_either()
    {
        // Unsigned, so no API could check it: the Anthropic request leaves it out too.
        AssistantMessage answer = ResponseReader.Read(await OpenAiBench.EventsAsync("reasoning-then-text", Ct)).Message;
        string body = Encoding.UTF8.GetString(Ag1.Providers.Anthropic.AnthropicRequest.Body(new ModelRequest("s", [new UserMessage("Go."), answer, new UserMessage("tail")], [], 100, ModelEffort.None), ProviderProfile.AnthropicDefault));

        Assert.Equal([new ThinkingBlock("Think first."), new TextBlock("Answer.")], answer.Blocks);
        Assert.DoesNotContain("Think first.", body, StringComparison.Ordinal);
        Assert.Contains("Answer.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("reasoning", Encoding.UTF8.GetString(OpenAiRequest.Body(new ModelRequest("s", [new UserMessage("Go."), answer, new UserMessage("tail")], [], 100, ModelEffort.None), ProviderProfile.LocalDefault)), StringComparison.Ordinal);
    }
}
