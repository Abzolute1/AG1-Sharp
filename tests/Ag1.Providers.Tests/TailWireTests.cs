using System.Text.Json;
using System.Text.Json.Nodes;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;

namespace Ag1.Providers.Tests;

/// <summary>
/// The harness states of a request on both wires (audit 2026-12-02, V1). Every answered request's state is recorded before its
/// answer. On the Anthropic wire it stands where it was sent, a text block of the user turn it followed, the first of a user's turn
/// whole and each later one with only the sections that changed; so the turns before an answer are, byte for byte, the turns of the
/// request it answered. On a hosted OpenAI-compatible wire only the live state is sent, so the messages before it are, byte for byte, the
/// messages of the request before without its live state; to a server on the owner's machine or network the states are written as on
/// the Anthropic wire, so each request is the one before it with only new messages after it (2026-12-11).
/// </summary>
public sealed class TailWireTests
{
    private const string First = "<harness-state>\nmode: interactive\ntainted: no\n</harness-state>\n<todo>\ntdo_1 [open] read a\n</todo>";
    private const string Second = "<harness-state>\nmode: interactive\ntainted: no\n</harness-state>\n<todo>\ntdo_1 [in_progress] read a\n</todo>\n<inspection>\na.txt current\n</inspection>";
    private const string Third = "<harness-state>\nmode: interactive\ntainted: yes\n</harness-state>\n<inspection>\na.txt current\n</inspection>";

    private static AssistantMessage Calls(string id) =>
        new([new ThinkingBlock("thinking about " + id, "sig-" + id), new ToolCallBlock(id, "read", """{"path":"a.txt"}""")]);

    /// <summary>Three requests of one turn, each the one before with its answer, its result and the next live state.</summary>
    private static ModelRequest[] Turn()
    {
        ModelMessage[] one = [new UserMessage("Read a."), new TailMessage(First)];
        ModelMessage[] two = [.. one, Calls("c1"), new ToolResultMessage("c1", "alpha", IsError: false), new TailMessage(Second)];
        ModelMessage[] three = [.. two, Calls("c2"), new ToolResultMessage("c2", "alpha", IsError: false), new TailMessage(Third)];
        return [Request(one), Request(two), Request(three)];
    }

    private static ModelRequest Request(IReadOnlyList<ModelMessage> messages) => new("system", messages, [], 4_096, ModelEffort.Medium);

    [Fact]
    public void On_the_Anthropic_wire_every_turn_before_an_answer_is_the_turn_its_request_sent()
    {
        ModelRequest[] requests = Turn();
        JsonArray[] bodies = [.. requests.Select(static request => Messages(AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault)))];

        for (int at = 1; at < bodies.Length; at++)
        {
            JsonArray earlier = bodies[at - 1];
            JsonArray later = bodies[at];
            Assert.Equal(earlier.ToJsonString(), new JsonArray([.. later.Take(earlier.Count).Select(static turn => turn!.DeepClone())]).ToJsonString());
            Assert.Equal("assistant", (string?)later[earlier.Count]!["role"]);
        }
    }

    [Fact]
    public void On_the_Anthropic_wire_a_later_state_of_a_turn_carries_only_its_changed_sections_and_a_new_prompt_starts_whole()
    {
        ModelRequest[] requests = Turn();
        string[] texts = [.. Texts(AnthropicRequest.Body(requests[2], ProviderProfile.AnthropicDefault))];

        Assert.Equal(["Read a.", First, "alpha", TailText.ChangedHeader + "\n<todo>\ntdo_1 [in_progress] read a\n</todo>\n<inspection>\na.txt current\n</inspection>", "alpha", TailText.ChangedHeader + "\n<harness-state>\nmode: interactive\ntainted: yes\n</harness-state>\n<todo>\n</todo>"], texts);

        // A new prompt begins a new turn of the user's: its state is written whole again.
        ModelRequest next = Request([.. requests[2].Messages, new AssistantMessage([new TextBlock("Done.")]), new UserMessage("Again."), new TailMessage(Third)]);
        Assert.Equal(Third, Texts(AnthropicRequest.Body(next, ProviderProfile.AnthropicDefault))[^1]);
        Assert.Equal(TailText.Unchanged, TailText.Of(Third, Third));
        Assert.Equal("not sections", TailText.Of("not sections", First));
    }

    [Fact]
    public void On_the_Anthropic_wire_the_cache_breakpoint_is_never_on_the_live_state_and_may_be_on_a_recorded_one()
    {
        ModelRequest request = Request([new UserMessage("Read a."), new TailMessage(First), new AssistantMessage([new TextBlock("Which?")]), new UserMessage("a.txt"), new TailMessage(Second)]);
        JsonArray turns = JsonNode.Parse(AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault))!["messages"]!.AsArray();

        JsonNode last = turns[^1]!["content"]!.AsArray()[^1]!;
        Assert.Null(last["cache_control"]);
        Assert.NotNull(turns[^1]!["content"]!.AsArray()[0]!["cache_control"]);
    }

    [Fact]
    public void With_turn_scoped_states_each_is_a_whole_system_message_cleared_at_the_next_user_message()
    {
        ProviderProfile profile = ProviderProfile.AnthropicDefault with { TurnScopedTails = true };
        ModelRequest[] requests = Turn();
        JsonArray turns = JsonNode.Parse(AnthropicRequest.Body(requests[2], profile))!["messages"]!.AsArray();

        string[] roles = [.. turns.Select(static turn => (string)turn!["role"]!)];
        Assert.Equal(["user", "system", "assistant", "user", "system", "assistant", "user", "system"], roles);
        Assert.All(turns.Where(static turn => string.Equals((string?)turn!["role"], "system", StringComparison.Ordinal)), static turn => Assert.Equal("next_user_message", (string?)turn!["clear_at"]));
        Assert.Equal(Second, (string?)turns[4]!["content"]);
        Assert.Contains(AnthropicRequest.ClearAtBeta, AnthropicRequest.Build(requests[2], profile).Headers.Single(static header => string.Equals(header.Key, "anthropic-beta", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
        Assert.DoesNotContain(AnthropicRequest.ClearAtBeta, AnthropicRequest.Build(requests[2], ProviderProfile.AnthropicDefault).Headers.Single(static header => string.Equals(header.Key, "anthropic-beta", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
    }

    [Fact]
    public void To_a_server_on_the_owners_machine_every_state_stands_where_it_was_sent_and_each_request_extends_the_one_before()
    {
        // The prompt-cache finding of 2026-12-11: a server that resumes from where the last prompt ended reads only what is new.
        ModelRequest[] requests = Turn();
        JsonArray[] bodies = [.. requests.Select(static request => JsonNode.Parse(OpenAiRequest.Body(request, ProviderProfile.LocalDefault))!["messages"]!.AsArray())];

        for (int at = 1; at < bodies.Length; at++)
        {
            JsonArray earlier = bodies[at - 1];
            Assert.Equal(earlier.ToJsonString(), new JsonArray([.. bodies[at].Take(earlier.Count).Select(static message => message!.DeepClone())]).ToJsonString());
            Assert.Equal("assistant", (string?)bodies[at][earlier.Count]!["role"]);
        }

        string[] contents = [.. bodies[2].Where(static message => message!["content"] is JsonValue && (string?)message["role"] is not "system").Select(static message => (string)message!["content"]!)];
        Assert.Equal(["Read a.", First, "alpha", TailText.ChangedLinesHeader + "\n<todo>\ntdo_1 [in_progress] read a\n</todo>\n<inspection>\na.txt current\n</inspection>", "alpha", TailText.ChangedLinesHeader + "\n<harness-state>\nmode: interactive\ntainted: yes\n</harness-state>\n<todo>\n</todo>"], contents);
        Assert.True(OpenAiRequest.KeepsStates(ProviderProfile.LocalDefault with { Local = false, Private = true }));
    }

    [Fact]
    public void To_a_server_on_the_owners_machine_a_long_section_that_changed_is_written_as_its_lines_added_and_gone()
    {
        // The review of 2026-12-11: every state kept stays in every later prompt, so a long list that changed one line costs that line.
        const string head = "<harness-state>\nmode: interactive\ntainted: no\n</harness-state>\n<todo>\n";
        string items = string.Join('\n', Enumerable.Range(1, 12).Select(static item => $"tdo_{item} [open] write module {item} of the spec"));
        string before = head + items + "\n</todo>";
        string after = head + items.Replace("tdo_3 [open]", "tdo_3 [in_progress]", StringComparison.Ordinal) + "\ntdo_13 [open] run the tests\n</todo>";

        Assert.Equal(TailText.ChangedLinesHeader + "\n<todo changed>\n+ tdo_3 [in_progress] write module 3 of the spec\n+ tdo_13 [open] run the tests\n- tdo_3 [open] write module 3 of the spec\n</todo changed>", TailText.Lines(after, before));

        // A section whose lines only moved is written whole, and one shorter whole than as lines is too.
        string moved = head + string.Join('\n', items.Split('\n').Reverse()) + "\n</todo>";
        Assert.Equal(TailText.ChangedLinesHeader + "\n" + moved[moved.IndexOf("<todo>", StringComparison.Ordinal)..], TailText.Lines(moved, before));
        Assert.Equal(TailText.Unchanged, TailText.Lines(before, before));
        Assert.Equal(before, TailText.Lines(before, null));
    }

    [Fact]
    public void To_a_server_on_the_owners_machine_a_state_after_a_users_message_is_written_after_the_state_before_it()
    {
        // The review of 2026-12-11: the state before the message still stands in view, so the next one is what changed since it.
        ModelMessage[] messages = [new UserMessage("Read a."), new TailMessage(First), new AssistantMessage([new TextBlock("Done.")]), new UserMessage("Again."), new TailMessage(First)];
        JsonArray body = JsonNode.Parse(OpenAiRequest.Body(Request(messages), ProviderProfile.LocalDefault))!["messages"]!.AsArray();

        Assert.Equal(TailText.Unchanged, (string?)body[^1]!["content"]);
        Assert.Equal(First, (string?)body[^4]!["content"]);
    }

    [Fact]
    public void To_a_server_on_the_owners_machine_with_a_window_below_the_threshold_only_the_live_state_is_sent()
    {
        // The window rule of the review of 2026-12-11: below ProviderProfile.KeepsStatesFromWindow a small window keeps its room for history.
        ProviderProfile small = ProviderProfile.LocalDefault with { ContextWindow = ProviderProfile.KeepsStatesFromWindow - 1, MaxOutputTokens = 8_192 };
        Assert.False(OpenAiRequest.KeepsStates(small));
        Assert.True(OpenAiRequest.KeepsStates(small with { ContextWindow = ProviderProfile.KeepsStatesFromWindow }));

        JsonArray messages = JsonNode.Parse(OpenAiRequest.Body(Turn()[2], small))!["messages"]!.AsArray();
        string[] states = [.. messages.Where(static message => ((string?)message!["content"])?.StartsWith("<harness-state>", StringComparison.Ordinal) == true || ((string?)message!["content"])?.StartsWith("[harness state:", StringComparison.Ordinal) == true).Select(static message => (string)message!["content"]!)];
        Assert.Equal([Third], states);
    }

    [Fact]
    public void To_a_server_on_the_owners_machine_a_state_is_written_whole_again_once_the_last_whole_one_stands_far_back_and_stays_so()
    {
        // The bound of the review of 2026-12-11: a result longer than it stands between the first state and the second.
        string longResult = new('x', TailText.LocalWholeAfter + 1);
        ModelMessage[] one = [new UserMessage("Read a."), new TailMessage(First)];
        ModelMessage[] two = [.. one, Calls("c1"), new ToolResultMessage("c1", longResult, IsError: false), new TailMessage(Second)];
        ModelMessage[] three = [.. two, Calls("c2"), new ToolResultMessage("c2", "alpha", IsError: false), new TailMessage(Third)];
        JsonArray[] bodies = [.. new[] { one, two, three }.Select(messages => JsonNode.Parse(OpenAiRequest.Body(Request(messages), ProviderProfile.LocalDefault))!["messages"]!.AsArray())];

        Assert.Equal(Second, (string?)bodies[1][^1]!["content"]);
        Assert.Equal(TailText.ChangedLinesHeader + "\n<harness-state>\nmode: interactive\ntainted: yes\n</harness-state>\n<todo>\n</todo>", (string?)bodies[2][^1]!["content"]);
        for (int at = 1; at < bodies.Length; at++)
        {
            JsonArray earlier = bodies[at - 1];
            Assert.Equal(earlier.ToJsonString(), new JsonArray([.. bodies[at].Take(earlier.Count).Select(static message => message!.DeepClone())]).ToJsonString());
        }
    }

    [Fact]
    public void To_a_server_on_the_owners_machine_the_live_state_is_sent_as_the_kernel_counts_it()
    {
        // The fixed cost of 2026-12-11: the Kernel counts the live state as TailText.Lines after the state the request shows before it, or
        // whole when there is none or the last whole one stands more than TailText.LocalWholeAfter back. The wire must send exactly that.
        ModelRequest[] requests = Turn();
        ModelMessage[] acrossTurns = [new UserMessage("Read a."), new TailMessage(First), new AssistantMessage([new TextBlock("Done.")]), new UserMessage("Again."), new TailMessage(Second)];
        string longResult = new('x', TailText.LocalWholeAfter + 1);
        ModelMessage[] farBack = [new UserMessage("Read a."), new TailMessage(First), Calls("c1"), new ToolResultMessage("c1", longResult, IsError: false), new TailMessage(Second)];
        foreach ((ModelRequest request, bool whole) in new[] { (requests[0], true), (requests[1], false), (requests[2], false), (Request(acrossTurns), false), (Request(farBack), true) })
        {
            string live = ((TailMessage)request.Messages[^1]).Text;
            string? previous = request.Messages.SkipLast(1).OfType<TailMessage>().LastOrDefault()?.Text;
            string counted = whole ? live : TailText.Lines(live, previous);
            Assert.Equal(counted, (string?)JsonNode.Parse(OpenAiRequest.Body(request, ProviderProfile.LocalDefault))!["messages"]!.AsArray()[^1]!["content"]);
        }
    }

    [Fact]
    public void On_a_hosted_OpenAI_compatible_wire_only_the_live_state_is_sent_and_the_history_before_it_is_the_one_before()
    {
        ProviderProfile hosted = ProviderProfile.LocalDefault with { Local = false, Private = false };
        Assert.False(OpenAiRequest.KeepsStates(hosted));
        ModelRequest[] requests = Turn();
        JsonArray[] bodies = [.. requests.Select(request => JsonNode.Parse(OpenAiRequest.Body(request, hosted))!["messages"]!.AsArray())];

        for (int at = 1; at < bodies.Length; at++)
        {
            // The request before, without its live state, is the front of this one.
            JsonArray earlier = bodies[at - 1];
            string before = new JsonArray([.. earlier.Take(earlier.Count - 1).Select(static message => message!.DeepClone())]).ToJsonString();
            Assert.Equal(before, new JsonArray([.. bodies[at].Take(earlier.Count - 1).Select(static message => message!.DeepClone())]).ToJsonString());
        }

        string[] states = [.. bodies[2].Where(static message => ((string?)message!["content"])?.StartsWith("<harness-state>", StringComparison.Ordinal) == true).Select(static message => (string)message!["content"]!)];
        Assert.Equal([Third], states);
        Assert.Equal(Third, (string?)bodies[2][^1]!["content"]);
    }

    [Fact]
    public void A_tail_only_change_leaves_every_other_byte_of_both_requests_untouched()
    {
        static ModelRequest WithTail(string marker) => Request(
            [new UserMessage("Read a."), new TailMessage(First), Calls("c1"), new ToolResultMessage("c1", "alpha", IsError: false),
                new TailMessage(Second.Replace("a.txt current", marker, StringComparison.Ordinal))]);

        ModelRequest before = WithTail("inspection-before");
        ModelRequest after = WithTail("inspection-after");
        Check(AnthropicRequest.Body(before, ProviderProfile.AnthropicDefault), AnthropicRequest.Body(after, ProviderProfile.AnthropicDefault));
        Check(OpenAiRequest.Body(before, ProviderProfile.LocalDefault), OpenAiRequest.Body(after, ProviderProfile.LocalDefault));
        ProviderProfile hosted = ProviderProfile.LocalDefault with { Local = false, Private = false };
        Check(OpenAiRequest.Body(before, hosted), OpenAiRequest.Body(after, hosted));

        static void Check(byte[] before, byte[] after)
        {
            int at = before.AsSpan().IndexOf("inspection-before"u8);
            Assert.True(at > 0);
            Assert.True(before.AsSpan(at + "inspection-before"u8.Length).IndexOf("inspection-before"u8) < 0);
            Assert.Equal<byte>([.. before.AsSpan(0, at), .. "inspection-after"u8, .. before.AsSpan(at + "inspection-before"u8.Length)], after);
        }
    }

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

    private static List<string> Texts(byte[] body)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        var texts = new List<string>();
        foreach (JsonElement turn in document.RootElement.GetProperty("messages").EnumerateArray())
        {
            foreach (JsonElement block in turn.GetProperty("content").EnumerateArray())
            {
                if (block.GetProperty("type").GetString() is "text")
                {
                    texts.Add(block.GetProperty("text").GetString()!);
                }
                else if (block.GetProperty("type").GetString() is "tool_result")
                {
                    texts.Add(block.GetProperty("content").GetString()!);
                }
            }
        }

        return texts;
    }
}
