using System.Text.Json.Nodes;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Tests.Support;
using Ag1.Providers.Anthropic;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context.Audit;

/// <summary>
/// Audit of 2026-12-02, context virtualization: an answer is bound to exactly what the model saw when it wrote it. A
/// provider that replays reasoning (Anthropic, preserved thinking) accepts a thinking block only when everything before
/// it is unchanged, and a prompt cache only hits on an unchanged prefix. So in every later request of a configuration
/// key, an answer must be preceded by exactly the messages of the request that produced it, tail included: the
/// history is append-only from the model's point of view (plan revision 62, blocker B-P5-01).
/// </summary>
public sealed class AnswerPrefixAuditTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<ModelEvent> ThinkThenRead(string path) =>
    [
        new ThinkingDelta("I will read the file first."),
        new ThinkingSignature("sig-1"),
        new ToolCallStart("c1", "read"),
        new ToolCallArgsDelta("c1", "{\"path\":\"" + path + "\"}"),
        new ToolCallEnd("c1"),
        new Usage(Input: 100, Output: 20),
        new Stop(StopReason.ToolUse),
    ];

    private static async Task<IReadOnlyList<ModelRequest>> TwoRequestsAsync()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ThinkThenRead("a.txt"), ModelScript.Say("Done."));
        bench.Tools.Files["a.txt"] = "alpha\n";
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        Kernel.Sessions.SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read a.txt.", Ct);
        Assert.Equal(2, bench.Model.Requests.Count);
        return bench.Model.Requests;
    }

    [Fact]
    public async Task An_answer_is_preceded_in_every_later_request_by_exactly_what_the_model_saw_when_it_wrote_it()
    {
        IReadOnlyList<ModelRequest> requests = await TwoRequestsAsync();
        ModelRequest asked = requests[0];
        ModelRequest later = requests[1];

        int answer = later.Messages.Select((message, index) => (message, index)).First(static pair => pair.message is AssistantMessage).index;
        Assert.True(answer == asked.Messages.Count, $"the answer stands after {answer} messages in the next request; the model wrote it after {asked.Messages.Count}");
        Assert.All(Enumerable.Range(0, asked.Messages.Count), at => Assert.True(RequestPrefix.SameBytes(asked.Messages[at], later.Messages[at]), $"message {at + 1} before the answer is not what the model saw"));
    }

    [Fact]
    public async Task On_the_Anthropic_wire_the_turns_before_a_replayed_thinking_block_are_the_turns_it_was_produced_after()
    {
        IReadOnlyList<ModelRequest> requests = await TwoRequestsAsync();
        JsonArray asked = Messages(AnthropicRequest.Body(requests[0], ProviderProfile.AnthropicDefault));
        JsonArray later = Messages(AnthropicRequest.Body(requests[1], ProviderProfile.AnthropicDefault));

        int thinking = Enumerable.Range(0, later.Count).First(at => later[at]!["content"]!.AsArray().Any(static block => string.Equals((string?)block!["type"], "thinking", StringComparison.Ordinal)));
        string before = new JsonArray([.. later.Take(thinking).Select(static turn => turn!.DeepClone())]).ToJsonString();
        Assert.Equal(asked.ToJsonString(), before);
    }

    /// <summary>The <c>messages</c> of an Anthropic body, with the cache breakpoints taken out: moving one is not an edit.</summary>
    private static JsonArray Messages(byte[] body)
    {
        JsonArray messages = JsonNode.Parse(body)!["messages"]!.AsArray();
        foreach (JsonNode? turn in messages)
        {
            foreach (JsonNode? block in turn!["content"]!.AsArray())
            {
                block!.AsObject().Remove("cache_control");
            }
        }

        return (JsonArray)messages.DeepClone();
    }
}
