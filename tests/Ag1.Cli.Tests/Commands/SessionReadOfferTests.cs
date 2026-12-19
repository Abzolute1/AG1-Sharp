using System.Text.Json;
using Ag1.Cli.Commands;
using Ag1.Cli.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s session read</c> and the decision card (the owner, 2026-12-10): the offer is printed under its turn, after the answers, with its
/// explanation, its question and its replies numbered from 1, and a line that says whether it waits, which reply the owner pressed, or that
/// they answered in their own words; a turn with no offer prints as before.
/// </summary>
public sealed class SessionReadOfferTests
{
    private static ConversationTurnBody Turn(ConversationOfferBody? offer) => new(
        new TurnId(7),
        31,
        "Is there an update?",
        false,
        [new ConversationAnswerBody(1, "Shall I install it now?", false, string.Empty, false, [], default, 1200, 80, 900)],
        Ag1.Contracts.Events.TurnOutcome.EndTurn,
        40)
    { Offer = offer };

    private static ConversationOfferBody Offer(string state, int? chosen = null) =>
        new("Install the update now?", "The update fixes the crash on start.", ["Install now", "Wait for 2.1"], state, chosen);

    [Fact]
    public void An_offer_prints_under_its_turn_with_its_question_its_replies_and_which_was_taken()
    {
        string open = SessionRead.Transcript(Turn(Offer(OfferStates.Open)), null);
        string chosen = SessionRead.Transcript(Turn(Offer(OfferStates.Chosen, 1)), null);
        string replied = SessionRead.Transcript(Turn(Offer(OfferStates.Replied)), null);

        Assert.EndsWith(
            "--- assistant, request 1, 1200 tokens in, 80 out, 900 ms\nShall I install it now?\n\n"
            + "--- offer, waiting for the owner\nThe update fixes the crash on start.\nInstall the update now?\n  1. Install now\n  2. Wait for 2.1\n\n",
            open,
            StringComparison.Ordinal);
        Assert.EndsWith("--- offer, reply 2 chosen\nThe update fixes the crash on start.\nInstall the update now?\n  1. Install now\n  2. Wait for 2.1   <- chosen\n\n", chosen, StringComparison.Ordinal);
        Assert.EndsWith("--- offer, answered in the owner's own words\nThe update fixes the crash on start.\nInstall the update now?\n  1. Install now\n  2. Wait for 2.1\n\n", replied, StringComparison.Ordinal);
        Assert.DoesNotContain("--- offer", SessionRead.Transcript(Turn(null), null), StringComparison.Ordinal);
    }

    [Fact]
    public void The_json_of_a_turn_holds_its_offer_and_how_it_was_answered_and_a_turn_without_one_has_no_offer()
    {
        static string Json(ConversationOfferBody? offer) =>
            JsonSerializer.Serialize(new JsonDocuments.SessionRead(CliJson.Version, null, [JsonMapping.Turn(Turn(offer), null)], null), CliJsonContext.Default.SessionRead);
        const string Words = "\"offer\":{\"question\":\"Install the update now?\",\"explanation\":\"The update fixes the crash on start.\",\"replies\":[\"Install now\",\"Wait for 2.1\"],";

        Assert.EndsWith(Words + "\"state\":\"open\"}}]}", Json(Offer(OfferStates.Open)), StringComparison.Ordinal);
        Assert.EndsWith(Words + "\"state\":\"chosen\",\"chosenReply\":2}}]}", Json(Offer(OfferStates.Chosen, 1)), StringComparison.Ordinal);
        Assert.EndsWith(Words + "\"state\":\"replied\"}}]}", Json(Offer(OfferStates.Replied)), StringComparison.Ordinal);
        Assert.DoesNotContain("\"offer\"", Json(null), StringComparison.Ordinal);
    }
}
