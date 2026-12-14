using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The decision card through the Host (the owner, 2026-12-10): the Host asks for replies after an answer that asks the owner something;
/// <c>conversation.read</c> gives the offer under its turn, open until the owner's next message, then chosen or answered in their own
/// words; a reply pressed is recorded as chosen only when the owner's own connection sent it, so an automation connection's message is
/// never a press; a turn read from before the card has no offer.
/// </summary>
public sealed class DecisionCardTests
{
    private const string Asking = "The update fixes the crash on start.\n\nShall I install it now?";
    private const string Offer = "{\"question\":\"Install the update now?\",\"explanation\":\"The update fixes the crash on start.\",\"choices\":[\"Install now\",\"Wait for 2.1\"]}";

    private static string Script => HostBench.Script(
        ModelScript.Say(Asking),
        ModelScript.Call(("o1", "submit_offer", Offer)),
        ModelScript.Say(Asking),
        ModelScript.Call(("o2", "submit_offer", Offer)),
        ModelScript.Say(Asking),
        ModelScript.Call(("o3", "submit_offer", Offer)),
        ModelScript.Say("Fine."));

    [Fact]
    public async Task An_offer_is_read_under_its_turn_open_then_chosen_by_the_owners_press_and_answered_by_anyone_elses()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, Script);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        TurnResultBody first = await owner.PromptAsync(session.SessionId, "Is there an update?");
        ConversationOfferBody open = (await ReadAsync(owner, session.SessionId))[0].Offer!;
        Assert.Equal(("Install the update now?", "The update fixes the crash on start.", OfferStates.Open, (int?)null), (open.Question, open.Explanation, open.State, open.Chosen));
        Assert.Equal(["Install now", "Wait for 2.1"], open.Choices, StringComparer.Ordinal);

        TurnResultBody second = await Send(owner, session.SessionId, "Wait for 2.1", new PromptOfferBody(first.TurnId, 1));
        TurnResultBody third = await Send(automation, session.SessionId, "Install now", new PromptOfferBody(second.TurnId, 0));
        await owner.PromptAsync(session.SessionId, "Never mind.");

        IReadOnlyList<ConversationTurnBody> turns = await ReadAsync(owner, session.SessionId);
        Assert.Equal((OfferStates.Chosen, (int?)1), (turns[0].Offer!.State, turns[0].Offer!.Chosen));
        Assert.Equal((OfferStates.Replied, (int?)null), (turns[1].Offer!.State, turns[1].Offer!.Chosen));
        Assert.Equal(OfferStates.Replied, turns[2].Offer!.State);
        Assert.Null(turns[3].Offer);
        Assert.Equal(
            [new OfferAnswered(first.TurnId, second.TurnId, 1), new OfferAnswered(second.TurnId, third.TurnId), new OfferAnswered(third.TurnId, turns[3].TurnId)],
            (await bench.EventsAsync()).OfType<OfferAnswered>());
        await owner.DisposeAsync();
    }

    [Fact]
    public async Task The_owners_message_without_a_press_answers_an_open_offer_in_their_own_words_even_when_it_is_a_replys_words()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, Script);

        TurnResultBody first = await owner.PromptAsync(session.SessionId, "Is there an update?");
        TurnResultBody second = await owner.PromptAsync(session.SessionId, "Install now");

        Assert.Equal(new OfferAnswered(first.TurnId, second.TurnId), Assert.Single((await bench.EventsAsync()).OfType<OfferAnswered>()));
        Assert.Equal((OfferStates.Replied, (int?)null), ((await ReadAsync(owner, session.SessionId))[0].Offer!.State, (await ReadAsync(owner, session.SessionId))[0].Offer!.Chosen));
        await owner.DisposeAsync();
    }

    private static Task<TurnResultBody> Send(TestClient client, SessionId session, string prompt, PromptOfferBody offer) =>
        client.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session, prompt, Offer: offer));

    private static async Task<IReadOnlyList<ConversationTurnBody>> ReadAsync(TestClient client, SessionId session) =>
        (await client.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session, ConversationLimits.MaxTurns))).Turns;
}
