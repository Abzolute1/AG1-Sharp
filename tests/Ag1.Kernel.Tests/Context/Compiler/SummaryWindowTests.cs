using Ag1.Contracts.Model;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compaction;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>Summarising expanded archives must not spend the room reserved for the answer.</summary>
public sealed class SummaryWindowTests
{
    [Fact]
    public void A_local_window_prices_the_same_multilingual_text_in_a_paste_a_tool_and_an_archive()
    {
        string text = string.Concat(Enumerable.Repeat("2026-04-17T08:35:21 INFO 処理完了 東京 → Ålesund 📦\n", 90));
        var user = new UserMessage(text);
        var item = new UserItem(1, user);
        ContextBudget normal = Branches.Budget(16_384);
        ContextBudget local = normal with { SmallLocalWindow = true };
        int paste = OpenAiCounter.LocalLiveState.Tokens(item, user, null, local);
        int result = OpenAiCounter.LocalLiveState.Tokens(item, new ToolResultMessage("id", text, false), null, local);
        Assert.True(paste >= text.Length * 3 / 5);
        Assert.Equal(paste + 2 * WireCounter.TemplateTokensPerMessage, result);
        Assert.Equal((long)paste + WireCounter.TemplateTokensPerMessage, CompactionView.SummaryTokens(user, local));
        Assert.Equal(normal.EstimateTokens(text.Length), OpenAiCounter.LocalLiveState.Tokens(item, user, null, normal));
        Assert.Equal(normal.EstimateTokens(text.Length), OpenAiCounter.Instance.Tokens(item, user, null, local));
    }

    [Fact]
    public void Unicode_and_dates_need_extra_room_without_charging_all_prose_as_dense_data()
    {
        string dates = string.Concat(Enumerable.Repeat("2026-11-19 08:05:21\n", 60));
        Assert.True(WireCounter.LocalTextUnits(dates) > dates.Length + 2 * dates.Count(char.IsAsciiDigit));
        string ids = string.Concat(Enumerable.Repeat("1a2b3 4c5:6d7+", 80));
        Assert.True(WireCounter.LocalTextUnits(ids) >= ids.Length * 5 / 2);
        string symbols = string.Concat(Enumerable.Repeat("👩‍💻 📦", 128));
        Assert.True(WireCounter.LocalTextUnits(symbols) >= 3 * symbols.Length);
        string prose = new string('b', 1_000) + "…";
        ContextBudget small = Branches.Budget(16_384) with { SmallLocalWindow = true };
        Assert.InRange(CompactionView.SummaryTokens(new UserMessage(prose), small),
            small.EstimateTokens(prose.Length), small.EstimateTokens(prose.Length) + WireCounter.TemplateTokensPerMessage + 2L);
        Assert.Equal(320, WireCounter.LocalTextUnits(new string('a', 320)));
    }

    [Fact]
    public void Expanded_numbered_archives_split_before_the_summary_can_overrun_a_local_window()
    {
        // The archive is expanded into user messages. Each would have cost just 3,000 tokens as plain prose.
        string row = "2026 inspection 440 shipment handling for terminal 773 total ";
        string dense = string.Concat(Enumerable.Repeat(row, 9_000 / row.Length));
        ContextBudget ordinary = Branches.Budget(16_384);
        ContextBudget local = ordinary with { SmallLocalWindow = true };
        ModelMessage[] messages = [new UserMessage(dense), new UserMessage(dense), new UserMessage(dense)];
        const int room = 10_500;
        Assert.Single(SummaryInput.Parts(messages, room, m => CompactionView.SummaryTokens(m, ordinary))!);
        List<List<ModelMessage>>? parts = SummaryInput.Parts(messages, room, m => CompactionView.SummaryTokens(m, local));
        Assert.NotNull(parts);
        Assert.Equal(2, parts.Count);
        Assert.Equal(messages, parts.SelectMany(static part => part));
        Assert.All(parts, part => Assert.InRange(part.Sum(m => CompactionView.SummaryTokens(m, local)), 1L, room));
    }

    [Fact]
    public void A_recalled_result_keeps_its_digit_cost_when_rendered_as_a_user_message()
    {
        string text = string.Concat(Enumerable.Repeat("item 3225 shipped to depot 11. ", 160));
        ContextBudget budget = Branches.Budget(16_384) with { SmallLocalWindow = true, Calibration = 0.85m };
        long expanded = CompactionView.SummaryTokens(new UserMessage(text), budget);
        Assert.Equal(expanded, CompactionView.SummaryTokens(new ToolResultMessage("id", text, false), budget));
        Assert.True(expanded >= text.Length / 2);
        Assert.True(expanded > budget.EstimateTokens(text.Length));
        var brief = new UserMessage("Check the earlier selection.");
        Assert.Equal(budget.EstimateTokens(brief.Text.Length) + WireCounter.TemplateTokensPerMessage,
            CompactionView.SummaryTokens(brief, budget));
    }
}
