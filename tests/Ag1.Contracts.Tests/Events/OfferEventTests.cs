using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// The decision card's events (the owner, 2026-12-10): an offer keeps its bounds (2 or 3 replies, a question of at most 140 characters, an
/// explanation of at most 280, replies of at most 40, one line each, no markup in a reply, none alike); a reply the owner wrote is recorded
/// without a choice and one pressed with it; a Host's turn and a client's message from before the card read as before.
/// </summary>
public sealed class OfferEventTests
{
    private static readonly TurnId Turn = new(5);

    public static TheoryData<string, string, string[]> OutOfBounds => new()
    {
        { "Install it now?", "Why.", ["Only one"] },
        { "Install it now?", "Why.", ["A", "B", "C", "D"] },
        { new string('q', 140) + "?", "Why.", ["Yes", "No"] },
        { "Install it now?", new string('e', 281), ["Yes", "No"] },
        { "Install it now?", "Why.", ["Yes", new string('n', 41)] },
        { "Install it now?", "Why.", ["Yes", "No "] },
        { "Install it now?\nOr not?", "Why.", ["Yes", "No"] },
        { "Install it now?", "Why.‮", ["Yes", "No"] },
        { "Install it now?", "Why.", ["Yes", "**No**"] },
        { "Install it now?", "Why.", ["Yes", "[No](https://example.com)"] },
        { "Install it now?", "Why.", ["Yes", "yes"] },
        { " ", "Why.", ["Yes", "No"] },
    };

    [Theory]
    [MemberData(nameof(OutOfBounds))]
    public void An_offer_out_of_its_bounds_is_refused(string question, string explanation, string[] choices)
    {
        Assert.NotNull(OfferLimits.Problem(new OfferMade(Turn, question, explanation, choices)));
    }

    [Fact]
    public void An_offer_at_its_bounds_is_accepted()
    {
        var offer = new OfferMade(Turn, new string('q', 139) + "?", new string('e', 280), ["Install now", new string('w', 40), "Ask me later"]);
        Assert.Null(OfferLimits.Problem(offer));
        Assert.Null(OfferLimits.Problem(new OfferMade(Turn, "Installer maintenant ?", "La mise à jour corrige le plantage.", ["Oui, installer", "Attendre la 2.1"])));
    }

    [Fact]
    public void A_reply_the_owner_wrote_is_recorded_without_a_choice_and_a_pressed_one_with_it()
    {
        string typed = Encoding.UTF8.GetString(EventRegistry.Encode(new OfferAnswered(Turn, new TurnId(7))));
        string pressed = Encoding.UTF8.GetString(EventRegistry.Encode(new OfferAnswered(Turn, new TurnId(7), 0)));

        Assert.DoesNotContain("choice", typed, StringComparison.Ordinal);
        Assert.Contains("\"choice\":0", pressed, StringComparison.Ordinal);
        Assert.Equal(new OfferAnswered(Turn, new TurnId(7)), EventRegistry.Decode(EventTypes.OfferAnswered, 1, Encoding.UTF8.GetBytes(typed)));
        Assert.Equal(new OfferAnswered(Turn, new TurnId(7), 0), EventRegistry.Decode(EventTypes.OfferAnswered, 1, Encoding.UTF8.GetBytes(pressed)));
    }

    [Fact]
    public void The_time_an_offers_request_took_is_kept_and_an_offer_recorded_without_it_reads_as_before()
    {
        var timed = new OfferMade(Turn, "Install it now?", "Why.", ["Yes", "No"], ElapsedMs: 1_234);
        string json = Encoding.UTF8.GetString(EventRegistry.Encode(timed));
        string untimed = Encoding.UTF8.GetString(EventRegistry.Encode(timed with { ElapsedMs = null }));

        Assert.Contains("\"elapsedMs\":1234", json, StringComparison.Ordinal);
        Assert.DoesNotContain("elapsedMs", untimed, StringComparison.Ordinal);
        Assert.Equal(timed, EventRegistry.Decode(EventTypes.OfferMade, 1, Encoding.UTF8.GetBytes(json)));
        Assert.Equal(timed with { ElapsedMs = null }, EventRegistry.Decode(EventTypes.OfferMade, 1, Encoding.UTF8.GetBytes(untimed)));
        Assert.NotEqual(timed, timed with { ElapsedMs = 1 });
    }

    [Fact]
    public void An_offer_the_harness_made_says_so_and_an_offer_without_an_origin_is_the_models_as_before()
    {
        // Plan first (2026-12-11): the harness's offer to plan a large goal first is marked; every offer recorded before has no origin.
        var harness = new OfferMade(Turn, "This goal is large: plan it first?", "Why.", ["Plan first", "Start now"], Origin: OfferOrigins.Harness);
        string json = Encoding.UTF8.GetString(EventRegistry.Encode(harness));
        string before = "{\"choices\":[\"Yes\",\"No\"],\"explanation\":\"Why.\",\"question\":\"Install it now?\",\"turnId\":\"" + Turn + "\"}";

        Assert.Contains("\"origin\":\"harness\"", json, StringComparison.Ordinal);
        Assert.Equal(harness, EventRegistry.Decode(EventTypes.OfferMade, 1, Encoding.UTF8.GetBytes(json)));
        Assert.Null(((OfferMade)EventRegistry.Decode(EventTypes.OfferMade, 1, Encoding.UTF8.GetBytes(before))).Origin);
        Assert.Null(OfferLimits.Problem(harness));
        Assert.Equal("an offer's origin is absent or 'harness'", OfferLimits.Problem(harness with { Origin = "model" }));
        Assert.NotEqual(harness, harness with { Origin = null });

        // The goal it waits on is kept with it (2026-12-11), read back whole, and only the harness's offer has one.
        var goal = new OfferedGoal("Build it", ["It works"], true, new GoalBudgets(10, 20, 30, 40), [new GoalRequirement("r1", "It builds", "dotnet.build")], true, ["SPEC.md"]);
        OfferMade waiting = harness with { Goal = goal };
        Assert.Equal(waiting, EventRegistry.Decode(EventTypes.OfferMade, 1, EventRegistry.Encode(waiting)));
        Assert.DoesNotContain("\"goal\"", json, StringComparison.Ordinal);
        Assert.Equal("only the harness's offer waits on a goal", OfferLimits.Problem(waiting with { Origin = null }));
        Assert.NotEqual(waiting, harness with { Goal = goal with { Objective = "Build it all" } });
    }

    [Fact]
    public void A_turn_from_a_Host_before_the_card_and_a_message_from_a_client_before_it_read_as_before()
    {
        using var turn = System.Text.Json.JsonDocument.Parse("{\"turnId\":\"" + Turn + "\",\"seq\":2,\"prompt\":\"Hi\",\"promptTruncated\":false,\"answers\":[],\"outcome\":\"endTurn\",\"endedSeq\":3}");
        using var send = System.Text.Json.JsonDocument.Parse("{\"sessionId\":\"" + new SessionId(1) + "\",\"prompt\":\"Hi\"}");

        Assert.Null(IpcBody.Decode<ConversationTurnBody>(turn.RootElement).Offer);
        Assert.Null(IpcBody.Decode<PromptSendBody>(send.RootElement).Offer);
    }
}
