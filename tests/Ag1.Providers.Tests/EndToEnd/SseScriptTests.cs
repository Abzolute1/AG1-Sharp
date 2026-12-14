using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Models;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.EndToEnd;

/// <summary>
/// The test writer of event streams (plan revision 68, design notes C5): every answer it
/// writes, read back by the real adapter of its protocol, is the same answer: the same text, the same calls with the same
/// arguments in order, the same stop, and the same usage once the protocol's increments are added up. It refuses what it
/// does not write, and an answer without exactly one stop.
/// </summary>
public sealed class SseScriptTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Answers()
    {
        var data = new TheoryData<string, string>();
        foreach (string protocol in (string[])["anthropic", "openai"])
        {
            foreach (string name in Named.Keys)
            {
                data.Add(protocol, name);
            }
        }

        return data;
    }

    private static Dictionary<string, IReadOnlyList<ModelEvent>> Named { get; } = new(StringComparer.Ordinal)
    {
        ["say"] = ModelScript.Say("Hello, \"world\" — ünïcode."),
        ["one call"] = ModelScript.Call(("call_01", "read", """{"path":"notes.txt"}""")),
        ["two calls"] = ModelScript.Call(("call_01", "read", """{"path":"a.txt"}"""), ("call_02", "write", """{"path":"b.txt","content":"x\ny","expectedSha256":"absent"}""")),
        ["text then call"] = [new TextDelta("First, "), new TextDelta("a look."), new ToolCallStart("call_07", "shell"), new ToolCallArgsDelta("call_07", """{"command":"dir"}"""), new ToolCallEnd("call_07"), new Usage(300, 40), new Stop(StopReason.ToolUse)],
        ["cached"] = [new TextDelta("Cached."), new Usage(2_048, 3, CachedInput: 1_800), new Stop(StopReason.EndTurn)],
        ["placeholder"] = [new ToolCallStart("call_09", "complete"), new ToolCallArgsDelta("call_09", "{\"summary\":\"done\",\"evidence\":[" + EndToEndFixtures.Receipts + "]}"), new ToolCallEnd("call_09"), new Usage(10, 5), new Stop(StopReason.ToolUse)],
        ["max tokens"] = [new TextDelta("Cut"), new Usage(10, 1), new Stop(StopReason.MaxTokens)],
    };

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Every_answer_written_is_read_back_by_the_real_adapter_as_the_same_answer(string protocol, string name)
    {
        IReadOnlyList<ModelEvent> answer = Named[name];
        ProviderProtocol which = string.Equals(protocol, "anthropic", StringComparison.Ordinal) ? ProviderProtocol.Anthropic : ProviderProtocol.OpenAiCompat;

        string stream = SseScript.For(which, answer, "a-model");
        IReadOnlyList<ModelEvent> read = await ReadAsync(which, stream);

        Assert.Equal(Neutral.Of(answer), Neutral.Of(read));
        Assert.DoesNotContain(read, static one => one is Error);
    }

    [Fact]
    public void The_placeholder_is_written_whole_inside_the_arguments_string()
    {
        foreach (ProviderProtocol protocol in (ProviderProtocol[])[ProviderProtocol.Anthropic, ProviderProtocol.OpenAiCompat])
        {
            Assert.Contains("[" + EndToEndFixtures.Receipts + "]", SseScript.For(protocol, Named["placeholder"], "a-model"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_event_the_writer_does_not_write_is_refused()
    {
        IReadOnlyList<ModelEvent> thinking = [new ThinkingDelta("hm"), new Stop(StopReason.EndTurn)];

        Assert.Throws<ArgumentException>(() => SseScript.Anthropic(thinking, "a-model"));
        Assert.Throws<ArgumentException>(() => SseScript.OpenAi(thinking, "a-model"));
    }

    [Fact]
    public void An_answer_without_exactly_one_stop_is_refused()
    {
        IReadOnlyList<ModelEvent> none = [new TextDelta("no end")];
        IReadOnlyList<ModelEvent> two = [new Stop(StopReason.EndTurn), new Stop(StopReason.EndTurn)];

        Assert.Throws<InvalidOperationException>(() => SseScript.Anthropic(none, "a-model"));
        Assert.Throws<InvalidOperationException>(() => SseScript.OpenAi(none, "a-model"));
        Assert.Throws<InvalidOperationException>(() => SseScript.Anthropic(two, "a-model"));
        Assert.Throws<InvalidOperationException>(() => SseScript.OpenAi(two, "a-model"));
    }

    private static async Task<IReadOnlyList<ModelEvent>> ReadAsync(ProviderProtocol protocol, string stream)
    {
        ScriptedEgress egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(stream));
        var time = new FakeTimeProvider();
        IModelProvider<ModelRequest, ModelEvent> adapter = protocol == ProviderProtocol.Anthropic ? new AnthropicProvider(egress, time) : new OpenAiCompatProvider(egress, time);
        ProviderProfile profile = protocol == ProviderProtocol.Anthropic ? ProviderProfile.AnthropicDefault : ProviderProfile.LocalDefault;
        var request = new ModelRequest("s", [new UserMessage("tail")], [], 1_000, ModelEffort.None);
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in adapter.StreamAsync(request, profile, Ct))
        {
            events.Add(one);
        }

        return events;
    }

    /// <summary>What an answer comes to for the Kernel: its text, its calls in order and which ended, its stop and its usage in all.</summary>
    private sealed record Neutral(string Text, string Calls, string Ended, StopReason? Stop, int Input, int Output, int CachedInput)
    {
        public static Neutral Of(IReadOnlyList<ModelEvent> events)
        {
            var text = new StringBuilder();
            var names = new List<(string Id, string Name)>();
            var arguments = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
            var ended = new List<string>();
            foreach (ModelEvent one in events)
            {
                switch (one)
                {
                    case TextDelta delta:
                        text.Append(delta.Text);
                        break;
                    case ToolCallStart call:
                        names.Add((call.Id, call.Name));
                        arguments[call.Id] = new StringBuilder();
                        break;
                    case ToolCallArgsDelta args:
                        arguments[args.Id].Append(args.Delta);
                        break;
                    case ToolCallEnd end:
                        ended.Add(end.Id);
                        break;
                }
            }

            Usage[] usage = [.. events.OfType<Usage>()];
            return new Neutral(
                text.ToString(),
                string.Join('|', names.Select(call => call.Id + " " + call.Name + " " + arguments[call.Id])),
                string.Join('|', ended),
                events.OfType<Stop>().SingleOrDefault()?.Reason,
                usage.Sum(static one => one.Input),
                usage.Sum(static one => one.Output),
                usage.Sum(static one => one.CachedInput));
        }
    }
}
