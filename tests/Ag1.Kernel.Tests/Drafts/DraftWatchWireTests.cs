using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Tests.Providers;
using Ag1.Kernel.Turns;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Kernel.Tests.Drafts;

/// <summary>
/// The running line's notices of a tool call being written (D-P8-65), per wire, from the bytes each provider streams through its real
/// adapter: a long call in many pieces names its tool and target and a size that grows, at most four times a second; a call that comes
/// whole (Gemini's always) gives one notice; a stream cut anywhere never throws and never names half a target; and the recorded
/// fixtures of the Anthropic and OpenAI-compatible wires, a call cut off mid-arguments among them, say what they hold.
/// </summary>
public sealed class DraftWatchWireTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Wires() => [.. DraftWires.Names];

    public static TheoryData<string> PieceWires() => ["anthropic", "openai", "responses"];

    [Theory]
    [MemberData(nameof(PieceWires))]
    public async Task A_long_call_in_many_pieces_names_its_tool_and_target_and_a_size_that_grows_at_most_four_times_a_second(string wire)
    {
        List<ModelEvent> events = await DraftWires.EventsAsync(wire, DraftWires.Body(wire, piece: 23), Ct);
        Assert.True(events.OfType<ToolCallArgsDelta>().Count() > 100, "the arguments arrive in many pieces");

        List<(TimeSpan At, TurnActivity Activity)> told = Watch(events);

        Assert.InRange(told.Count, 8, 40);
        Assert.All(told, static notice => Assert.Equal((TurnActivityStates.Drafting, "write", 1), (notice.Activity.State, notice.Activity.Tool, notice.Activity.Call)));
        Assert.Equal((DraftWires.Arguments.Length, DraftWires.Path), (told[^1].Activity.Chars, told[^1].Activity.Target));

        // The path is named as soon as it is whole, near the start of the arguments, and never taken back.
        int named = told.FindIndex(static notice => notice.Activity.Target is not null);
        Assert.InRange(told[named].Activity.Chars, 1, 60);
        Assert.All(told.Skip(named), static notice => Assert.Equal(DraftWires.Path, notice.Activity.Target));
        for (int index = 1; index < told.Count; index++)
        {
            Assert.True(told[index].Activity.Chars > told[index - 1].Activity.Chars, "each notice says more was written");

            // A notice that only says the size waits a quarter of a second; the one that names the target and the last one do not.
            if (index != named && index != told.Count - 1)
            {
                Assert.True(told[index].At - told[index - 1].At >= DraftWatch.Interval, $"notice {index} came {(told[index].At - told[index - 1].At).TotalMilliseconds} ms after the one before");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Wires))]
    public async Task A_call_that_arrives_whole_gives_one_notice_with_its_size_and_target(string wire)
    {
        List<ModelEvent> events = await DraftWires.EventsAsync(wire, DraftWires.Body(wire, piece: DraftWires.Arguments.Length), Ct);
        long written = events.OfType<ToolCallArgsDelta>().Sum(static delta => (long)delta.Delta.Length);

        (TimeSpan _, TurnActivity activity) = Assert.Single(Watch(events));

        Assert.Equal(new TurnActivity(TurnActivityStates.Drafting, "write", 1, written, DraftWires.Path), activity);
        Assert.InRange(written, DraftWires.Arguments.Length - 20, DraftWires.Arguments.Length + 20);
    }

    [Theory]
    [MemberData(nameof(Wires))]
    public async Task A_stream_cut_anywhere_never_throws_and_never_names_half_a_target(string wire)
    {
        byte[] whole = DraftWires.Body(wire, piece: 7);
        for (int cut = 0; cut < whole.Length; cut += Math.Max(1, whole.Length / 97))
        {
            List<ModelEvent> events = await DraftWires.EventsAsync(wire, whole[..cut], Ct);

            List<(TimeSpan At, TurnActivity Activity)> told = Watch(events);

            Assert.All(told, static notice => Assert.True(notice.Activity.Target is null or DraftWires.Path, $"half a target: {notice.Activity.Target}"));
            Assert.All(told, static notice => Assert.Equal("write", notice.Activity.Tool));
        }
    }

    [Fact]
    public async Task The_recorded_anthropic_call_cut_off_mid_arguments_is_told_by_its_size_alone()
    {
        List<(TimeSpan At, TurnActivity Activity)> told = Watch(await AnthropicBench.EventsAsync("stop-max-tokens-with-call", Ct));

        Assert.Equal(new TurnActivity(TurnActivityStates.Drafting, "read", 1, 13, Target: null), Assert.Single(told).Activity);
    }

    [Fact]
    public async Task The_recorded_calls_of_the_anthropic_and_openai_compatible_wires_name_their_file()
    {
        TurnActivity anthropic = Watch(await AnthropicBench.EventsAsync("tool-single", Ct))[^1].Activity;
        TurnActivity openAi = Watch(await OpenAiBench.EventsAsync("tool-single", Ct))[^1].Activity;

        Assert.Equal(("read", "a.txt"), (anthropic.Tool, anthropic.Target));
        Assert.Equal(("read", "a.txt"), (openAi.Tool, openAi.Target));
    }

    /// <summary>What a watch tells of <paramref name="events"/> when each comes <see cref="Step"/> after the one before, and when.</summary>
    private static List<(TimeSpan At, TurnActivity Activity)> Watch(IEnumerable<ModelEvent> events)
    {
        var time = new FakeTimeProvider();
        var observer = new Notices(time);
        var watch = new DraftWatch(observer, SessionId.FromValue(1), TurnId.FromValue(2), time);
        foreach (ModelEvent one in events)
        {
            watch.See(one);
            time.Advance(Step);
        }

        return observer.Told;
    }

    private sealed class Notices(FakeTimeProvider time) : ISessionObserver
    {
        private readonly DateTimeOffset _start = time.GetUtcNow();

        public List<(TimeSpan At, TurnActivity Activity)> Told { get; } = [];

        public void OnActivity(SessionId sessionId, TurnId turnId, TurnActivity activity) => Told.Add((time.GetUtcNow() - _start, activity));

        public void OnAssistantText(SessionId sessionId, TurnId turnId, string text)
        {
        }

        public void OnToolCall(SessionId sessionId, TurnId turnId, string tool, string summary)
        {
        }

        public void OnToolResult(SessionId sessionId, TurnId turnId, string tool, bool failed)
        {
        }
    }
}
