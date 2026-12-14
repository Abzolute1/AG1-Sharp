using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// What an answer shows beside its text (plan revision 73, C15): a token rate only under text, so the steps of a turn
/// that only called tools stay quiet. The answers are test data, built by hand.
/// </summary>
public sealed class AnswerItemTests
{
    [Fact]
    public void A_rate_shows_under_an_answer_with_text_and_not_under_a_step_that_only_called_tools()
    {
        var spoke = new AnswerItem("trn_a", 2, "Done.", false, string.Empty, false, [], OutputTokens: 30, ElapsedMs: 1_000);
        var called = new AnswerItem("trn_a", 1, string.Empty, false, "Look first.", false, ["ls"], OutputTokens: 20, ElapsedMs: 1_000);
        var untimed = spoke with { ElapsedMs = 0 };

        Assert.Equal((true, false, false), (spoke.HasRate, called.HasRate, untimed.HasRate));
        Assert.Equal((true, "Tools: ls"), (called.HasTools, called.ToolsLine));
    }
}
