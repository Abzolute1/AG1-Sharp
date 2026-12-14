using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The line under a turn that reached the model's output limit (the live campaign of 2026-12-04): an answer cut off in its text says it
/// stops there; one cut off while the model was still thinking, which shows no text at all, says so instead of looking empty.
/// </summary>
public sealed class TurnOutcomeLineTests
{
    [Fact]
    public void A_turn_cut_off_in_its_text_says_the_answer_stops_there_and_one_cut_off_while_thinking_says_that()
    {
        var spoke = new AnswerItem("trn_a", 1, "Rivers are", false, "Plan the essay.", false, [], OutputTokens: 400, ElapsedMs: 7_000);
        var thought = new AnswerItem("trn_b", 1, string.Empty, false, "Check 9973 by trial division", false, [], OutputTokens: 150, ElapsedMs: 3_000);

        string cutInText = new TurnItem("trn_a", 1, "Write an essay.", false, [spoke], TurnOutcome.MaxTokens, 9).OutcomeLine;
        string cutInThinking = new TurnItem("trn_b", 1, "Which are prime?", false, [thought], TurnOutcome.MaxTokens, 9).OutcomeLine;

        Assert.Equal("The answer reached the model's output limit and stops here. Send \"continue\" to have it go on.", cutInText);
        Assert.Equal("The model reached its output limit while still thinking, before it answered. Send \"continue\", or ask for a smaller step.", cutInThinking);
    }
}
