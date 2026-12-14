using System.Text.Json.Nodes;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Tests.Context.Compiler;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;

namespace Ag1.Kernel.Tests.Context.Audit;

/// <summary>
/// Audit of 2026-12-02, context virtualization: CV-3 as the providers check it, not as a set of ids. Over the 500
/// generated conversations of the compiler's property tests, compiled down to every rung, then written by the real
/// request builders: on the Anthropic wire every <c>tool_use</c> is answered in the very next user turn, whose
/// <c>tool_result</c> blocks come first; on the OpenAI-compatible wire every <c>tool_calls</c> entry is answered by the
/// <c>tool</c> messages that follow it, before anything else.
/// </summary>
public sealed class WirePairingAuditTests
{
    private static readonly int[] Windows = [8_000, 20_000, 60_000, 200_000];

    private static bool Is(JsonNode? node, string member, string value) => string.Equals((string?)node![member], value, StringComparison.Ordinal);

    private static IEnumerable<(int Seed, ModelRequest Request)> Requests() =>
        Enumerable.Range(1, 500).Select(static seed =>
        {
            Branches branch = Branches.Generate(seed, turns: 1 + (seed % 12));
            CompileOptions options = Branches.Options(Windows[seed % Windows.Length]);
            CompileResult result = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options with { Budget = options.Budget with { LowWater = 0 } });
            return (seed, new ModelRequest("system", [.. result.Projection, new UserMessage("<harness-state>\n</harness-state>")], [], 1_000, ModelEffort.Medium));
        });

    [Fact]
    public void CV3_on_the_Anthropic_wire_every_tool_use_is_answered_first_thing_in_the_next_user_turn()
    {
        foreach ((int seed, ModelRequest request) in Requests())
        {
            JsonArray turns = JsonNode.Parse(AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault))!["messages"]!.AsArray();
            for (int at = 0; at < turns.Count; at++)
            {
                string[] calls = [.. turns[at]!["content"]!.AsArray().Where(static block => Is(block, "type", "tool_use")).Select(static block => (string)block!["id"]!)];
                if (calls.Length == 0)
                {
                    continue;
                }

                Assert.True(at + 1 < turns.Count && Is(turns[at + 1], "role", "user"), $"seed {seed}: turn {at} calls tools and no user turn follows");
                JsonNode?[] next = [.. turns[at + 1]!["content"]!.AsArray()];
                string[] answered = [.. next.TakeWhile(static block => Is(block, "type", "tool_result")).Select(static block => (string)block!["tool_use_id"]!)];
                Assert.True(calls.Order(StringComparer.Ordinal).SequenceEqual(answered.Order(StringComparer.Ordinal), StringComparer.Ordinal), $"seed {seed}: turn {at} calls {string.Join(',', calls)}; the next turn answers {string.Join(',', answered)} first");
            }
        }
    }

    [Fact]
    public void CV3_on_the_OpenAI_compatible_wire_every_tool_call_is_answered_by_the_tool_messages_that_follow_it()
    {
        foreach ((int seed, ModelRequest request) in Requests())
        {
            JsonArray messages = JsonNode.Parse(OpenAiRequest.Body(request, ProviderProfile.LocalDefault))!["messages"]!.AsArray();
            for (int at = 0; at < messages.Count; at++)
            {
                if (messages[at]!["tool_calls"] is not JsonArray calls)
                {
                    continue;
                }

                string[] ids = [.. calls.Select(static call => (string)call!["id"]!)];
                string[] answered = [.. messages.Skip(at + 1).TakeWhile(static message => Is(message, "role", "tool")).Select(static message => (string)message!["tool_call_id"]!)];
                Assert.True(ids.Order(StringComparer.Ordinal).SequenceEqual(answered.Order(StringComparer.Ordinal), StringComparer.Ordinal), $"seed {seed}: message {at} calls {string.Join(',', ids)}; the messages after it answer {string.Join(',', answered)}");
            }
        }
    }
}
