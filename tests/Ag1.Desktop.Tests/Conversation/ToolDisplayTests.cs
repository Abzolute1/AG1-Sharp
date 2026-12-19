using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// How tool calls, reasoning and a turn's footer are said (plan revision 74, C17). The items are test data, built by hand
/// as <c>conversation.read</c> would give them.
/// </summary>
public sealed class ToolDisplayTests
{
    [Theory]
    [InlineData("write", "notes.md", "Writing notes.md…", "Wrote notes.md")]
    [InlineData("read", "README.md", "Reading README.md…", "Read README.md")]
    [InlineData("shell", "Get-ChildItem -File", "Running Get-ChildItem -File…", "Ran Get-ChildItem -File")]
    [InlineData("todo", "", "Updating the to-do list…", "Updated the to-do list")]
    [InlineData("repo", "", "Reading the repository…", "Read the repository")]
    [InlineData("future_tool", "x", "Using future_tool x…", "Used future_tool x")]
    public void A_call_is_said_with_its_verb_and_what_it_acted_on(string tool, string summary, string running, string done)
    {
        Assert.Equal(running, ToolPhrases.Running(tool, summary));
        Assert.Equal(done, ToolPhrases.Done(tool, summary));
    }

    [Theory]
    [InlineData("done", null, false, "")]
    [InlineData("failed", "'notes.txt' does not exist. (AG1-PTH-005)", true, "Failed: 'notes.txt' does not exist.")]
    [InlineData("failed", "Check (AG1-PTH-005) first", true, "Failed: Check (AG1-PTH-005) first")]
    [InlineData("failed", "Name (AG1-not a code)", true, "Failed: Name (AG1-not a code)")]
    [InlineData("failed", "AG1-TOL-003", true, "Failed: the tool failed")]
    [InlineData("denied", "the approval expired", true, "Not allowed: the approval expired")]
    [InlineData("cancelled", null, true, "Stopped")]
    [InlineData("refused", "'path' is required", true, "Not run: the tool did not accept these arguments: 'path' is required")]
    [InlineData("notRun", null, true, "Not run: the turn ended first")]
    [InlineData("running", null, false, "")]
    public void A_call_that_did_not_succeed_says_why(string outcome, string? detail, bool problem, string line)
    {
        var call = new ToolCallItem("trn_a", "c1", "read", "notes.txt", """{"path":"notes.txt"}""", outcome, detail);

        Assert.Equal((problem, line), (call.IsProblem, call.ProblemLine));
        string said = string.Equals(outcome, "running", StringComparison.Ordinal) ? "Reading notes.txt…" : "Read notes.txt";
        Assert.Equal(said, call.Line);
        Assert.Equal("conversation.call.trn_a.c1", call.AutomationId);
        Assert.Equal(problem ? said + ". " + call.KindWord + ": " + line : said, call.AccessibleName);
    }

    [Fact]
    public void A_turn_has_one_copy_of_all_its_text_and_one_rate_over_all_its_steps()
    {
        AnswerItem step = new("trn_a", 1, string.Empty, false, "Look first.", false, ["read"], OutputTokens: 20, ElapsedMs: 1_000);
        AnswerItem said = new("trn_a", 2, "It says hello.", false, string.Empty, false, [], OutputTokens: 40, ElapsedMs: 1_000);
        var turn = new TurnItem("trn_a", 1, "Read it.", false, [step, said], TurnOutcome.EndTurn, 9);
        var silent = turn with { Answers = [step] };

        Assert.Equal("It says hello.", turn.CopyText);
        Assert.True(turn.HasCopy);
        Assert.Equal("conversation.copy.trn_a", turn.CopyId);
        Assert.Equal("60 tokens in 2.0 s, 30 tokens/s overall", turn.Rate);
        Assert.Equal((false, string.Empty), (silent.HasCopy, silent.Rate));
    }

    [Fact]
    public void With_the_servers_timings_a_turn_says_its_decode_rate_and_the_prompts_reading_apart()
    {
        // Plan revision 75, C18: test data in the figures of the owner's trial.
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            AnswerItem step = new("trn_a", 1, string.Empty, false, string.Empty, false, ["read"], OutputTokens: 132, ElapsedMs: 4_400, Timing: new ServerTiming(527, 1_501_420, 132, 2_886_150));
            AnswerItem said = new("trn_a", 2, "Hello.", false, string.Empty, false, [], OutputTokens: 285, ElapsedMs: 24_900, Timing: new ServerTiming(7_252, 18_530_290, 285, 6_336_020));
            AnswerItem cached = said with { Timing = new ServerTiming(0, 0, 285, 6_336_020) };
            AnswerItem untimed = said with { Timing = null };
            AnswerItem unstarted = said with { Timing = new ServerTiming(9, 1_000, 0, 0) };

            Assert.Equal("285 tokens · 45.0 tokens/s · read 7,252 tokens in 18.5 s", RateText.Of([said]));
            Assert.Equal("417 tokens · 45.2 tokens/s · read 7,779 tokens in 20.0 s", RateText.Of([step, said]));
            Assert.Equal("285 tokens · 45.0 tokens/s", RateText.Of([cached]));
            Assert.Equal("417 tokens in 29.3 s, 14 tokens/s overall", RateText.Of([step, untimed]));
            Assert.Equal("0 tokens · read 9 tokens in 0.0 s", RateText.Of([unstarted]));
            Assert.Equal(string.Empty, RateText.Of([]));
            Assert.Equal(said.Rate, RateText.Of([said]));
            Assert.Equal("45.0 tokens/s", RateText.PerSecond(285, 6_336_020));
            Assert.Equal(string.Empty, RateText.PerSecond(1, 0));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void The_closed_thought_shows_its_first_words_on_one_line()
    {
        AnswerItem brief = new("trn_a", 1, "x", false, "The user\nwants a square.", false, [], 1, 1);
        AnswerItem longer = brief with { Thinking = new string('a', 200) };

        Assert.Equal("The user wants a square.", brief.ThinkingPreview);
        Assert.Equal(97, longer.ThinkingPreview.Length);
        Assert.EndsWith("…", longer.ThinkingPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void Calls_from_a_Host_before_C17_are_shown_by_name()
    {
        AnswerItem older = new("trn_a", 3, string.Empty, false, string.Empty, false, ["read", "shell"], 1, 1);

        Assert.Equal(["Read", "Ran"], older.CallItems.Select(static call => call.Line), StringComparer.Ordinal);
        Assert.Equal(["3-0", "3-1"], older.CallItems.Select(static call => call.CallId), StringComparer.Ordinal);
    }
}
