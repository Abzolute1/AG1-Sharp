using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// A turn the harness started to carry a goal on, in the conversation (plan revision 171, row D-P8-93): its start says so, and it is
/// shown as the harness's quiet line, "Goal continued, turn 2", closed until opened on the harness's words, never as a message of the
/// owner's; the owner's turn beside it is the owner's message as before, and a turn from a Host or journal before the field is the
/// owner's too, whatever its words say. The Host's turns are test data.
/// </summary>
public sealed class ContinuedTurnTests
{
    private const string Statement = "[From the harness, not the owner] The goal is not complete yet, so the harness starts this turn to continue it.\nBudget left: 290 model requests.";

    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000c");
    private static readonly TurnId Owners = TurnId.Parse("trn_0000000000000000000000000000000c");
    private static readonly TurnId Harness = TurnId.Parse("trn_0000000000000000000000000000000d");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_the_harness_started_is_its_quiet_line_that_opens_on_its_words_and_the_owners_turn_stays_the_owners_message()
    {
        ConversationTurnBody owners = Turn(Owners, 10, "Tidy the notes", "Started.");
        ConversationTurnBody harness = Turn(Harness, 20, Statement, "Still at it.") with { GoalTurn = 2 };
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([owners, harness], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        TranscriptBlock[] blocks = ui.Read(() => conversation.Transcript.Blocks.ToArray());
        PromptBlock prompt = Assert.Single(blocks.OfType<PromptBlock>());
        ContinuedBlock continued = Assert.Single(blocks.OfType<ContinuedBlock>());

        Assert.Equal((TypedId.Format(Owners), "Tidy the notes"), ui.Read(() => (prompt.TurnId, prompt.Text)));
        Assert.Equal(
            (TypedId.Format(Harness), "Goal continued, turn 2", Statement, false, true),
            ui.Read(() => (continued.TurnId, continued.Line, continued.Text, continued.IsExpanded, continued.StartsTurn)));
        Assert.Equal("conversation.continued." + TypedId.Format(Harness), continued.AutomationId);
        Assert.EndsWith("Show what the harness told the model", continued.AutomationName, StringComparison.Ordinal);
        Assert.DoesNotContain(blocks.OfType<PromptBlock>(), static block => block.Text.Contains("[From the harness", StringComparison.Ordinal));

        // The harness's turn keeps its answer, under the line.
        Assert.True(Array.IndexOf(blocks, continued) < Array.IndexOf(blocks, blocks.OfType<AnswerBlock>().Last()));

        ui.Read(() =>
        {
            continued.Toggle();
            return true;
        });
        Assert.True(ui.Read(() => continued.IsExpanded));
        Assert.EndsWith("Hide what the harness told the model", ui.Read(() => continued.AutomationName), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_turn_from_a_journal_before_the_field_is_the_owners_message_whatever_its_words()
    {
        // As a Host before plan revision 171 answers: no goalTurn, so the turn is the owner's, shown as their message as it was.
        const string Words = "[From the harness, not the owner] Go on.";
        string older = $$"""{"turnId":"{{TypedId.Format(Harness)}}","seq":20,"prompt":"{{Words}}","promptTruncated":false,"answers":[],"outcome":"endTurn","endedSeq":21}""";
        using var parsed = JsonDocument.Parse(older);
        ConversationTurnBody read = IpcBody.Decode<ConversationTurnBody>(parsed.RootElement);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([read], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        TranscriptBlock[] blocks = ui.Read(() => conversation.Transcript.Blocks.ToArray());
        Assert.Null(read.GoalTurn);
        Assert.Empty(blocks.OfType<ContinuedBlock>());
        Assert.Equal(Words, ui.Read(() => Assert.Single(blocks.OfType<PromptBlock>()).Text));
    }

    [Fact]
    public async Task A_goals_turn_cut_at_its_request_limit_shows_no_limit_line_and_its_continuation_follows()
    {
        // Row D-P8-122: the cut is the goal's way of carrying its work on, so the turn says nothing of a limit; its next turn's quiet line does.
        ConversationTurnBody cut = Turn(Owners, 10, "Build the game", "Working.") with { Outcome = TurnOutcome.RequestLimit, UnderGoal = true };
        ConversationTurnBody harness = Turn(Harness, 20, Statement, "Still at it.") with { GoalTurn = 2, UnderGoal = true };
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([cut, harness], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        TranscriptBlock[] blocks = ui.Read(() => conversation.Transcript.Blocks.ToArray());

        Assert.Empty(blocks.OfType<OutcomeBlock>());
        Assert.Single(blocks.OfType<ContinuedBlock>());
    }

    [Fact]
    public async Task A_turn_cut_at_a_request_limit_outside_a_goal_says_how_far_it_got_and_that_a_reply_carries_on()
    {
        // A session with a cap of its own, or a journal from before plain turns had none (row D-P8-122).
        ConversationTurnBody first = Turn(Owners, 10, "Build the game", "Working.");
        ConversationTurnBody cut = first with
        {
            Outcome = TurnOutcome.RequestLimit,
            Answers = [first.Answers[0], first.Answers[0] with { Request = 2 }, first.Answers[0] with { Request = 3 }],
        };
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([cut], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        TranscriptBlock[] blocks = ui.Read(() => conversation.Transcript.Blocks.ToArray());

        OutcomeBlock outcome = Assert.Single(blocks.OfType<OutcomeBlock>());
        Assert.Equal(("The turn stopped after 3 model requests. Reply to carry on.", false), ui.Read(() => (outcome.Text, outcome.IsFailure)));
    }

    private static ConversationTurnBody Turn(TurnId turn, long seq, string prompt, string answer) => new(
        turn,
        seq,
        prompt,
        PromptTruncated: false,
        [new ConversationAnswerBody(1, answer, TextTruncated: false, string.Empty, ThinkingTruncated: false, [], Ag1.Contracts.Model.StopReason.EndTurn, 10, 5, 200)],
        TurnOutcome.EndTurn,
        seq + 1);
}
