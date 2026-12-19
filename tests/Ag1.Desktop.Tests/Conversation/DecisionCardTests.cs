using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The decision card in the conversation (the owner, 2026-12-10): the offer is its turn's last block; only the latest turn's unanswered
/// offer shows buttons, and only while nothing runs; a press sends exactly the reply's words as the owner's message, with which reply it
/// was, and a message the owner types is sent as ever and takes the buttons away just the same; once the Host reads the answer the card
/// stays as text; a conversation opened again shows an unanswered card's buttons again. The Host's turns are test data.
/// </summary>
public sealed class DecisionCardTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000c");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000c");
    private static readonly TurnId Second = TurnId.Parse("trn_0000000000000000000000000000000d");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_latest_turns_unanswered_offer_shows_buttons_the_recommended_reply_first_and_an_answered_one_is_text()
    {
        ConversationTurnBody[] turns = [Turn(First, 10, Offer(OfferStates.Replied)), Turn(Second, 20, Offer(OfferStates.Open))];
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody(turns, More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        OfferBlock[] cards = ui.Read(() => conversation.Transcript.Blocks.OfType<OfferBlock>().ToArray());
        Assert.Equal(2, cards.Length);
        Assert.Equal((false, "You answered in your own words."), ui.Read(() => (cards[0].IsLive, cards[0].Line)));
        Assert.Equal((true, string.Empty, false), ui.Read(() => (cards[1].IsLive, cards[1].Line, cards[1].HasLine)));
        Assert.True(ui.Read(() => conversation.Offers.HasLive));
        Assert.Equal([("Install now", true), ("Wait for 2.1", false)], ui.Read(() => cards[1].Choices.Select(static choice => (choice.Text, choice.IsRecommended)).ToArray()));
        Assert.Equal(("Install the update now?", "The update fixes the crash on start."), ui.Read(() => (cards[1].Question, cards[1].Explanation)));

        // The card is its turn's last block: it sits at the transcript's end, above the message box.
        Assert.Same(cards[1], ui.Read(() => conversation.Transcript.Blocks[^1]));
        Assert.Equal("conversation.offer." + TypedId.Format(Second) + ".1", cards[1].Choices[1].AutomationId);
    }

    [Fact]
    public async Task An_older_unanswered_offer_and_one_while_a_turn_runs_show_no_buttons()
    {
        ConversationTurnBody[] older = [Turn(First, 10, Offer(OfferStates.Open)), Turn(Second, 20, null)];
        ConversationTurnBody[] running = [Turn(First, 10, Offer(OfferStates.Open)), Turn(Second, 20, null) with { Outcome = null, EndedSeq = null }];

        foreach (ConversationTurnBody[] turns in new[] { older, running })
        {
            await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody(turns, More: false)));
            var ui = new InlineUi();
            await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
            await conversation.LoadAsync(Ct);

            OfferBlock card = ui.Read(() => Assert.Single(conversation.Transcript.Blocks.OfType<OfferBlock>()));
            Assert.Equal((false, false), ui.Read(() => (card.IsLive, conversation.Offers.HasLive)));
            Assert.Equal("Replies offered: Install now · Wait for 2.1", ui.Read(() => card.Line));
        }
    }

    [Fact]
    public async Task A_press_sends_exactly_the_replys_words_with_which_it_was_and_the_card_becomes_text()
    {
        string state = OfferStates.Open;
        var ended = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Read(state)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => ended.Task));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        OfferBlock card = ui.Read(() => conversation.Transcript.Blocks.OfType<OfferBlock>().Single());

        ui.Read(() =>
        {
            card.Choices[1].Choose();
            card.Choices[0].Choose();
            return true;
        });
        await host.UntilAsync(UiMethods.PromptSend, 1);

        // Gone at once, before the Host has read the answer; a second press sends nothing.
        Assert.Equal((false, false), ui.Read(() => (card.IsLive, conversation.Offers.HasLive)));
        PromptSendBody sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(("Wait for 2.1", new PromptOfferBody(First, 1), (IReadOnlyList<string>?)null), (sent.Prompt, sent.Offer, sent.Attachments));

        state = OfferStates.Chosen;
        ended.SetResult(new TurnResultBody(Second, TurnOutcome.EndTurn, 1, string.Empty, BlockedOnApproval: false));
        await conversation.Offers.Sending;
        await conversation.LoadAsync(Ct);
        Assert.Equal((false, "You chose “Wait for 2.1”."), ui.Read(() => (card.IsLive, card.Line)));
    }

    [Fact]
    public async Task A_typed_reply_is_sent_as_ever_answers_the_card_and_is_the_same_kind_of_message_as_a_press()
    {
        string state = OfferStates.Open;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Read(state)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => Task.FromResult(new TurnResultBody(Second, TurnOutcome.EndTurn, 1, string.Empty, BlockedOnApproval: false))));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        OfferBlock card = ui.Read(() => conversation.Transcript.Blocks.OfType<OfferBlock>().Single());

        // Nothing about the message box or sending is held back while the card shows: the typed message goes as it would without one.
        await conversation.SendAsync("Install it tonight instead");
        state = OfferStates.Replied;
        await conversation.LoadAsync(Ct);

        PromptSendBody typed = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(new PromptSendBody(Session, "Install it tonight instead"), typed);
        Assert.Equal((false, false, "You answered in your own words."), ui.Read(() => (card.IsLive, conversation.Offers.HasLive, card.Line)));

        // A press is the same message, the reply's words as the prompt, and only says which reply it was.
        await using ScriptedConnection again = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, Read(OfferStates.Open))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => Task.FromResult(new TurnResultBody(Second, TurnOutcome.EndTurn, 1, string.Empty, BlockedOnApproval: false))));
        await using var other = new ConversationViewModel(again.Connection, ui, TypedId.Format(Session));
        await other.LoadAsync(Ct);
        ui.Read(() =>
        {
            other.Transcript.Blocks.OfType<OfferBlock>().Single().Choices[0].Choose();
            return true;
        });
        await other.Offers.Sending;
        PromptSendBody pressed = Assert.Single(again.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(new PromptSendBody(Session, "Install now"), pressed with { Offer = null });
    }

    [Fact]
    public async Task A_conversation_opened_again_shows_an_unanswered_cards_buttons_again()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, Read(OfferStates.Open)));
        var ui = new InlineUi();
        await using (var closed = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session)))
        {
            await closed.LoadAsync(Ct);
        }

        await using var reopened = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await reopened.LoadAsync(Ct);

        Assert.True(ui.Read(() => reopened.Offers.HasLive && reopened.Transcript.Blocks.OfType<OfferBlock>().Single().IsLive));
    }

    private static ConversationBody Read(string state) => new(
        [
            Turn(First, 10, Offer(state, string.Equals(state, OfferStates.Chosen, StringComparison.Ordinal) ? 1 : null)),
            .. string.Equals(state, OfferStates.Open, StringComparison.Ordinal) ? Array.Empty<ConversationTurnBody>() : [Turn(Second, 20, null)],
        ],
        More: false);

    private static ConversationOfferBody Offer(string state, int? chosen = null) =>
        new("Install the update now?", "The update fixes the crash on start.", ["Install now", "Wait for 2.1"], state, chosen);

    private static ConversationTurnBody Turn(TurnId turn, long seq, ConversationOfferBody? offer) => new(
        turn,
        seq,
        "Is there an update?",
        PromptTruncated: false,
        [new ConversationAnswerBody(1, "Shall I install it now?", TextTruncated: false, string.Empty, ThinkingTruncated: false, [], Ag1.Contracts.Model.StopReason.EndTurn, 10, 5, 200)],
        TurnOutcome.EndTurn,
        seq + 1)
    { Offer = offer };
}
