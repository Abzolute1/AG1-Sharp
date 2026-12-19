using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

public sealed class PairingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bad_ids_do_not_make_records_reducible_and_a_valid_sibling_does_not_repair_a_broken_answer(bool link)
    {
        Slot[] slots =
        [
            Answer(0, "orphan", "valid"),
            Result(1, "valid"),
            Answer(2, "a"),
            Result(3, "a"),
            Answer(4, "a", "b"),
            Result(5, "b"),
            Result(6, "without-call"),
            Answer(7, "duplicate-reply"),
            Result(8, "duplicate-reply"),
            Result(9, "duplicate-reply"),
            Answer(10, "again", "again"),
            Result(11, "again"),
        ];

        var pairs = ContextCompiler.MarkPairs(slots, results: 0, linkResults: link);

        Assert.Equal([false, true, false, false, false, true, false, false, false, false, false, false], slots.Select(static slot => slot.Paired));
        Assert.All(slots, static slot => Assert.False(slot.HasResults));
        Assert.Equal(1, pairs["orphan"].Caller);
        Assert.Equal(3, pairs["a"].Caller);
        Assert.Equal(0, pairs["without-call"].Caller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Result_links_use_history_order_for_distinct_case_sensitive_ids_and_never_link_backwards(bool link)
    {
        Slot[] slots =
        [
            Result(0, "before"),
            Answer(1, "a", "A", "third"),
            Result(2, "third"),
            Result(3, "A"),
            Answer(4, "before"),
            Result(5, "a"),
        ];

        ContextCompiler.MarkPairs(slots, results: 4, linkResults: link);

        Assert.All(slots, static slot => Assert.True(slot.Paired));
        Assert.False(slots[4].HasResults);
        Assert.Equal(link, slots[1].HasResults);
        if (link)
        {
            Assert.Equal([2, 3, 5], slots[1].Results.Select(static slot => slot.Index));
        }
    }

    private static Slot Answer(int index, params string[] ids)
    {
        using JsonDocument arguments = JsonDocument.Parse("{}");
        AssistantBlock[] blocks = [.. ids.Select(id => new ToolCallBlock(id, "read", arguments.RootElement.Clone()))];
        return new Slot(index, new AssistantItem(index + 1, new AssistantMessage(blocks)), Rung.Verbatim);
    }

    private static Slot Result(int index, string id) =>
        new(index, Branches.Result(index + 1, id, "read", "result", stored: null), Rung.Verbatim);
}
