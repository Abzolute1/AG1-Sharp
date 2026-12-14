using System.Text;
using Ag1.Contracts.Model;
using Ag1.LiveSmoke;
using Ag1.Providers.Anthropic;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The client side of scenario c: whether the product's next request is its previous one with turns appended, breakpoint markers
/// aside, and if not, the first path where it departs.
/// </summary>
public sealed class PrefixCheckTests
{
    private static readonly ThinkingBlock Thought = new("thinking", "sig-1");

    [Fact]
    public void The_products_next_request_of_a_tool_loop_keeps_the_earlier_one_as_its_prefix()
    {
        ModelMessage[] first = [new UserMessage("Read notes.txt."), new AssistantMessage([Thought, new ToolCallBlock("call_1", "read", """{"path":"notes.txt"}""")]), new ToolResultMessage("call_1", "colour = blue", IsError: false)];
        ModelMessage[] second = [.. first, new AssistantMessage([new ThinkingBlock("more", "sig-2"), new ToolCallBlock("call_2", "grep", """{"pattern":"colour"}""")]), new ToolResultMessage("call_2", "1: colour = blue", IsError: false)];

        RequestFacts earlier = Facts(first);
        RequestFacts later = Facts(second);

        Assert.Equal(PrefixCheck.Stable, PrefixCheck.Compare(earlier, later));
        Assert.Equal((1, 2), (earlier.ThinkingBlocksSent, later.ThinkingBlocksSent));
        Assert.Equal(["read", "grep"], later.ToolCallsSent);
    }

    [Fact]
    public void A_tail_that_is_taken_away_again_is_named_by_its_path()
    {
        ModelMessage[] first = [new UserMessage("Read notes.txt."), new AssistantMessage([Thought, new ToolCallBlock("call_1", "read", "{}")]), new ToolResultMessage("call_1", "x", IsError: false), new UserMessage("<state>step 1</state>")];
        ModelMessage[] second = [.. first[..3], new AssistantMessage([new TextBlock("done")]), new UserMessage("next")];

        Assert.Equal("messages.2.content.1 (text) was removed (the earlier request's last message)", PrefixCheck.Compare(Facts(first), Facts(second)));
    }

    [Fact]
    public void An_earlier_message_rewritten_is_named_and_a_changed_head_is_said()
    {
        ModelMessage[] first = [new UserMessage("one"), new AssistantMessage([new TextBlock("a")]), new UserMessage("two")];
        ModelMessage[] rewritten = [new UserMessage("one, edited"), new AssistantMessage([new TextBlock("a")]), new UserMessage("two"), new AssistantMessage([new TextBlock("b")]), new UserMessage("three")];

        Assert.Equal("messages.0.content.0 (text) changed", PrefixCheck.Compare(Facts(first), Facts(rewritten)));
        Assert.Equal("the head changed: model, tools, system, thinking or effort", PrefixCheck.Compare(Facts(first), Facts(first, system: "another system")));
    }

    [Fact]
    public void A_body_without_messages_has_no_history_to_compare()
    {
        RequestFacts facts = RequestFacts.Parse(Encoding.UTF8.GetBytes("""{"model":"claude-sonnet-5-5"}"""));

        Assert.Empty(facts.Messages);
        Assert.Equal(PrefixCheck.Stable, PrefixCheck.Compare(facts, facts));
    }

    private static RequestFacts Facts(IReadOnlyList<ModelMessage> messages, string system = "system") =>
        RequestFacts.Parse(AnthropicRequest.Build(new ModelRequest(system, messages, [], 1_000, ModelEffort.None), GuardRails.Profile(GuardRailTests.Settings())).Body!.Value);
}
