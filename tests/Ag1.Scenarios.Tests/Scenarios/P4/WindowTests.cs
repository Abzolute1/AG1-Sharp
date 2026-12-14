using Ag1.Scenarios.Tests.Support;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// The scenarios' window (plan revision 53, V3): the room for history that P4.7's 8,000 tokens gave is kept, and the window grows
/// by the head of the tools added since; and since a profile whose head is more than half its target is refused (audit 2026-12-02,
/// V4), the room is at least the head.
/// </summary>
public sealed class WindowTests
{
    [Fact]
    public void The_window_keeps_the_room_for_history_that_8000_tokens_gave_and_never_less_than_its_head()
    {
        int room = ScenarioWindow.HistoryRoom;
        int head = ScenarioWindow.HeadTokens(null);
        Kernel.Context.Compiler.ContextBudget budget = Kernel.Context.Compiler.ContextBudget.From(ScenarioWindow.Options, 4_096);

        Assert.InRange(room, 1, 4_960);
        Assert.InRange(budget.Target - head, Math.Max(room, head + 1), Math.Max(room, head + 1) + 1);
        Assert.True(head * 2 <= budget.Target, $"a head of {head} tokens is more than half the target of {budget.Target}");
    }

    [Fact]
    public void The_low_water_mark_keeps_at_least_the_room_that_8000_tokens_gave_there()
    {
        int room = ScenarioWindow.LowWaterRoom;
        Kernel.Context.Compiler.ContextBudget budget = Kernel.Context.Compiler.ContextBudget.From(ScenarioWindow.Options);

        // 8,000 tokens: a target of 4,960, a low-water mark of 3,868; less the head of the P3 tools, which today's system prompt
        // has made larger than that mark, so that this room can be none at all.
        Assert.True(room <= 3_868, room.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.InRange(ScenarioWindow.LowWater, 0.55m, 0.90m);
        Assert.True(budget.LowWater - ScenarioWindow.HeadTokens(null) >= room, $"the low-water mark leaves {budget.LowWater - ScenarioWindow.HeadTokens(null)} tokens for history, less than {room}");
    }
}
