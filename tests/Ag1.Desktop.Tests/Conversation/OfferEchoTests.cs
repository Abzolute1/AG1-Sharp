using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// A decision card says nothing twice (the coordinator's correction of 2026-12-10): its question is left out when it is the answer's
/// closing sentence again, and its quiet box when the end of the answer holds the explanation word for word; a card of buttons alone is fine.
/// </summary>
public sealed class OfferEchoTests
{
    private const string Answer = "The update fixes the crash on start, but installing it restarts the service and drops the two open connections.\n\nInstall the update now?";

    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000e");
    private static readonly TurnId Turn = TurnId.Parse("trn_0000000000000000000000000000000e");

    [Theory]
    [InlineData("Install the update now?")]
    [InlineData("  install   the update NOW  ")]
    [InlineData("Install the update now.")]
    [InlineData("**Install the update now?**")]
    public void The_answers_closing_question_again_is_a_repeat_whatever_its_case_spacing_or_closing_marks(string question) =>
        Assert.True(OfferEcho.RepeatsQuestion(Answer, question));

    [Theory]
    [InlineData("Install the update tonight?")]
    [InlineData("Restart the service now?")]
    public void A_question_the_answer_did_not_end_with_is_no_repeat(string question) =>
        Assert.False(OfferEcho.RepeatsQuestion(Answer, question));

    [Fact]
    public void The_last_sentence_is_taken_from_the_last_line_after_its_last_full_stop()
    {
        Assert.Equal("Install the update now?", OfferEcho.LastSentence(Answer));
        Assert.Equal("Shall I go on?", OfferEcho.LastSentence("It is done. Shall I go on?\n"));
        Assert.True(OfferEcho.RepeatsQuestion("Both builds passed. Which one should I ship?", "Which one should I ship?"));
    }

    [Theory]
    [InlineData("The update fixes the crash on start, but installing it restarts the service and drops the two open connections.")]
    [InlineData("the update fixes the crash on start but installing it restarts the service")]
    [InlineData("Installing it restarts the service and drops the two open connections")]
    [InlineData("The update fixes the crash on start, but installing it restarts the service and drops the two open connections. Install it?")]
    [InlineData("")]
    public void An_explanation_the_answers_end_holds_or_little_more_than_one_of_its_paragraphs_is_a_copy(string explanation) =>
        Assert.True(OfferEcho.RepeatsExplanation(Answer, explanation));

    [Theory]
    [InlineData("Install now restarts the service and drops two connections. Waiting keeps the crash until 2.1.")]
    [InlineData("Waiting keeps the crash on start until 2.1 is out.")]
    [InlineData("art")]
    public void An_explanation_that_says_what_the_replies_lead_to_is_kept(string explanation) =>
        Assert.False(OfferEcho.RepeatsExplanation(Answer, explanation));

    [Fact]
    public async Task A_card_under_an_answer_that_says_it_all_shows_buttons_alone_and_one_that_adds_shows_its_box()
    {
        foreach ((string explanation, string question, bool box, bool asked) in new[]
        {
            ("The update fixes the crash on start, but installing it restarts the service and drops the two open connections.", "Install the update now?", false, false),
            ("Install now restarts the service and drops two connections. Waiting keeps the crash until 2.1.", "Install the update now?", true, false),
            ("Install now restarts the service and drops two connections. Waiting keeps the crash until 2.1.", "Install it tonight or wait?", true, true),
        })
        {
            ConversationTurnBody turn = new(
                Turn,
                10,
                "Is there an update?",
                PromptTruncated: false,
                [new ConversationAnswerBody(1, Answer, TextTruncated: false, string.Empty, ThinkingTruncated: false, [], Ag1.Contracts.Model.StopReason.EndTurn, 10, 5, 200)],
                TurnOutcome.EndTurn,
                11)
            { Offer = new ConversationOfferBody(question, explanation, ["Install now", "Wait for 2.1"], OfferStates.Open) };
            await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([turn], More: false)));
            var ui = new InlineUi();
            await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
            await conversation.LoadAsync(TestContext.Current.CancellationToken);

            OfferBlock card = ui.Read(() => Assert.Single(conversation.Transcript.Blocks.OfType<OfferBlock>()));
            Assert.Equal((box, asked, true, 2), ui.Read(() => (card.ShowsExplanation, card.ShowsQuestion, card.IsLive, card.Choices.Count)));

            // What is left out is still the card's: a screen reader is told the question, and the buttons are as they were.
            Assert.Equal("Decision: " + question, ui.Read(() => card.AutomationName));
        }
    }
}
