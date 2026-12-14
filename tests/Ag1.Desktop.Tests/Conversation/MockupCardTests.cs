using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// A mockup's card in the conversation (the owner's request of 2026-12-10): each <c>mockup</c> call that showed one is followed by a
/// compact card with its title, name, the version stored and its size, read once from what the call stored through
/// <c>conversation.result</c>; a fragment as tall as its content says its width only; a call that failed has no card; and Show asks the
/// shell to bring the board forward at that version, only once the version is known and the shell can. The Host's turns are test data.
/// </summary>
public sealed class MockupCardTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000c");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000c");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_mockup_shown_has_a_card_with_its_title_version_and_size_and_Show_brings_that_version_forward()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn()], More: false))
            .Answer<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, static read => Task.FromResult(Result(read, read.CallId switch
            {
                "c1" => """{"source":"mockup","text":"Showed.","mockup":{"name":"home","title":"Home","version":2,"width":960,"height":600,"measured":true,"shown":true}}""",
                _ => """{"source":"mockup","text":"Showed.","mockup":{"name":"card","version":1,"width":640,"height":480,"measured":false,"shown":true}}""",
            }))));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        var shown = new List<(string Name, int Version)>();
        await conversation.LoadAsync(Ct);

        MockupBlock[] cards = ui.Read(() => conversation.Transcript.Blocks.OfType<MockupBlock>().ToArray());
        Assert.Equal(2, cards.Length);
        await Task.WhenAll(cards.Select(static card => card.Reading));

        // Its title and line; the card whose arguments the Host cut is named by the call's summary until what it stored says more.
        Assert.Equal(
            [("Home", "home · version 2 · 960 wide", "conversation.mockup.trn_0000000000000000000000000000000c.mockup1"), ("card", "card · version 1 · 640x480", "conversation.mockup.trn_0000000000000000000000000000000c.mockup2")],
            ui.Read(() => cards.Select(static card => (card.Title, card.Line, card.AutomationId)).ToArray()));
        Assert.Equal("Mockup Home: home · version 2 · 960 wide", cards[0].AutomationName);

        // Each card follows the step that showed it, and a failed call has none.
        Assert.Equal(["work", "mockup", "work", "mockup", "work", "text"], ui.Read(() => conversation.Transcript.Blocks.Where(static block => block is not PromptBlock and not OutcomeBlock).Select(static block => block switch
        {
            WorkBlock => "work",
            MockupBlock => "mockup",
            AnswerBlock => "text",
            _ => block.GetType().Name,
        }).ToArray()));

        // Show waits for a shell that can show it; then asks for exactly that mockup and version.
        Assert.False(cards[0].CanShow);
        cards[0].Show();
        Assert.Empty(shown);
        // A Show the pane could not say the failure of says it on the card, until a Show that works.
        const string Why = "The background service could not be reached, so the mockup was not shown.";
        conversation.Transcript.Results!.ShowMockup = (name, version) =>
        {
            shown.Add((name, version));
            return Task.FromResult(string.Equals(name, "card", StringComparison.Ordinal) && shown.Count < 3 ? Why : null);
        };
        Assert.True(ui.Read(() => cards[0].CanShow));
        ui.Post(cards[0].Show);
        ui.Post(cards[1].Show);
        await ui.Read(() => cards[1].Showing);
        Assert.Equal([("home", 2), ("card", 1)], shown);
        Assert.Equal((null, Why, "Mockup card: " + Why), ui.Read(() => (cards[0].Problem, cards[1].Line, cards[1].AutomationName)));
        ui.Post(cards[1].Show);
        await ui.Read(() => cards[1].Showing);
        Assert.Equal((null, "card · version 1 · 640x480"), ui.Read(() => (cards[1].Problem, cards[1].Line)));

        // What each stored was read once.
        Assert.Equal(["c1", "c2"], host.Bodies<CallResultReadBody>(UiMethods.ConversationResult).Select(static read => read.CallId).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private static CallResultBody Result(CallResultReadBody read, string text) =>
        new(Session, First, read.Request ?? 1, read.CallId, "mockup", CallOutcomes.Done, text, 0, text.Length);

    /// <summary>The turn: a mockup, a second whose arguments the Host cut, a read, and a mockup the tool refused.</summary>
    private static ConversationTurnBody Turn() => new(
        First,
        Seq: 10,
        "Sketch the home screen.",
        PromptTruncated: false,
        [
            new ConversationAnswerBody(1, string.Empty, false, string.Empty, false, ["mockup", "mockup", "read", "mockup"], StopReason.ToolUse, 10, 10, 100,
            [
                new ConversationCallBody("c1", "mockup", "home", """{"name":"home","html":"<h1>Home</h1>","title":"Home"}""", CallOutcomes.Done, Level: CallLevels.Complete),
                new ConversationCallBody("c2", "mockup", "card", """{"name":"card","html":"<h1>Ca""", CallOutcomes.Done, Level: CallLevels.Complete),
                new ConversationCallBody("c3", "read", "NOTES.md", """{"path":"NOTES.md"}""", CallOutcomes.Done, Level: CallLevels.Complete),
                new ConversationCallBody("c4", "mockup", "Bad Name", """{"name":"Bad Name","html":"x"}""", CallOutcomes.Refused, "name must be a-z"),
            ]),
            new ConversationAnswerBody(2, "Two mockups.", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100),
        ],
        TurnOutcome.EndTurn,
        12,
        2_000);
}
