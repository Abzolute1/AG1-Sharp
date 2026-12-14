using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// The harness's offer to plan a large goal first, through the Host (2026-12-11): on until the owner turns it off for every session; the
/// card reads as the harness's, and a message with the reply's words, as a terminal sends it, starts the goal plan first.
/// </summary>
public sealed class PlanOfferSessionTests
{
    private static readonly string[] Criteria = [.. Enumerable.Range(1, 8).Select(static i => string.Create(CultureInfo.InvariantCulture, $"Rule {i} holds"))];

    [Fact]
    public async Task A_large_goal_is_offered_plan_first_until_the_owner_turns_the_offer_off()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("project"));
        string script = HostBench.Script(ModelScript.Say("Planning."), ModelScript.Say("Planning."), ModelScript.Say("Planning."), ModelScript.Say("Planning."));
        SessionInfoBody first = await owner.CreateSessionAsync(workspace.WorkspaceId, script);

        SessionSettingsBody before = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        TurnResultBody offered = await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(first.SessionId, "Build the store", Criteria));
        ConversationOfferBody card = (await TurnsAsync(owner, first))[0].Offer!;
        await owner.PromptAsync(first.SessionId, "Plan first");
        IReadOnlyList<ConversationTurnBody> answered = await TurnsAsync(owner, first);

        Assert.Null(before.PlanOffer);
        Assert.Equal((TurnOutcome.EndTurn, 0, 0), (offered.Outcome, offered.Requests, answered[0].Answers.Count));
        Assert.Equal((OfferOrigins.Harness, OfferStates.Open, "Plan first"), (card.Origin, card.State, card.Choices[0]));
        Assert.Equal((OfferStates.Chosen, 0), (answered[0].Offer!.State, answered[0].Offer!.Chosen));
        Assert.StartsWith("Goal: Build the store", answered[1].Prompt, StringComparison.Ordinal);
        Assert.True(answered[1].UnderGoal);

        SessionSettingsBody off = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(PlanOffer: false));
        SessionInfoBody second = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done."), ModelScript.Say("Done."), ModelScript.Say("Done."), ModelScript.Say("Done.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(second.SessionId, "Build the store", Criteria));
        HostCallException oneSession = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(second.SessionId, PlanOffer: true)));

        Assert.False(off.PlanOffer);
        ConversationTurnBody started = (await TurnsAsync(owner, second))[0];
        Assert.Null(started.Offer);
        Assert.True(started.UnderGoal);
        Assert.Contains("for every session at once", oneSession.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Plan first", true)]
    [InlineData("Not now, tell me what you would plan.", false)]
    public async Task After_a_restart_the_reply_starts_the_goal_plan_first_and_the_owners_own_words_start_none(string answer, bool starts)
    {
        // 2026-12-11: the goal waits in the journal with the card, so pressing it after a restart starts it exactly as before.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("project"));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Planning.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Criteria));
        OfferMade offer = Assert.Single((await bench.EventsAsync()).OfType<OfferMade>());
        await owner.DisposeAsync();

        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();
        ConversationOfferBody card = (await TurnsAsync(again, session))[0].Offer!;
        await again.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session.SessionId, answer, Offer: starts ? new PromptOfferBody(offer.TurnId, 0) : null));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal((OfferStates.Open, OfferOrigins.Harness), (card.State, card.Origin));
        Assert.Equal(starts ? 0 : null, Assert.Single(events.OfType<OfferAnswered>()).Choice);
        if (starts)
        {
            GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
            Assert.Equal((GoalMode.PlanFirst, "Build the store"), (started.Mode, started.Objective));
            Assert.Equal(Criteria, started.Criteria);
        }
        else
        {
            Assert.Empty(events.OfType<GoalStarted>());
        }
    }

    [Fact]
    public async Task A_script_starts_a_large_goal_at_once()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("project"));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done."), ModelScript.Say("Done."), ModelScript.Say("Done.")));

        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Criteria, NoPlanOffer: true));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<OfferMade>());
        Assert.Equal(GoalMode.Direct, Assert.Single(events.OfType<GoalStarted>()).Mode);
    }

    [Fact]
    public void A_harness_card_recorded_without_its_goal_reads_as_expired_and_the_models_cards_as_before()
    {
        var turn = new Domain.Ids.TurnId(3);
        var bodies = new Events.OfferBodies();
        var model = new Events.OfferBodies();
        Events.OfferBodies.Collect(new OfferMade(turn, "Plan it first?", "Why.", ["Plan first", "Start now"], Origin: OfferOrigins.Harness), _ => bodies);
        Events.OfferBodies.Collect(new OfferMade(turn, "Install it?", "Why.", ["Yes", "No"]), _ => model);

        Assert.Equal(OfferStates.Expired, bodies.Body()!.State);
        Assert.Equal(OfferStates.Open, model.Body()!.State);
    }

    private static async Task<IReadOnlyList<ConversationTurnBody>> TurnsAsync(TestClient owner, SessionInfoBody session) =>
        (await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, ConversationLimits.MaxTurns))).Turns;
}
