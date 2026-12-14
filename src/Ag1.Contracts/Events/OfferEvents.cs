using Ag1.Domain.Ids;

namespace Ag1.Contracts.Events;

// The decision card of 2026-12-10: when a turn ends with a question that is the owner's to answer, the harness asks the same model, in one
// small request of its own, for the question, a short explanation and two or three replies, and offers them as buttons. Both events are
// new types under ADR-14; a journal without them reads as before.

/// <summary>
/// <c>offer.made</c>: replies offered to the owner for the question that ended turn <paramref name="TurnId"/>, appended before its
/// <c>turn.ended</c>. Every word is the model's, checked for its length and for characters that would change how it reads; the first choice
/// is the one the answer recommends, when it recommends one.
/// </summary>
/// <param name="TurnId">The turn whose answer ends in the question.</param>
/// <param name="Question">The question, one line of at most <see cref="OfferLimits.MaxQuestion"/> characters.</param>
/// <param name="Explanation">One or two sentences on what each reply leads to, at most <see cref="OfferLimits.MaxExplanation"/> characters.</param>
/// <param name="Choices">The replies, <see cref="OfferLimits.MinChoices"/> to <see cref="OfferLimits.MaxChoices"/>, each the exact text a click sends.</param>
/// <param name="ElapsedMs">How long the request that made the offer took, in milliseconds (2026-12-11), so that a run can be measured; absent in a journal written before.</param>
/// <param name="Origin">
/// Who made the offer (plan first, schema 16): <see cref="OfferOrigins.Harness"/> when the harness made it by its own rule, without asking
/// the model, as the suggestion to plan a large goal first; absent when the model's words make it, as every offer before.
/// </param>
/// <param name="Goal">
/// With a harness offer only (2026-12-11): the goal it waits on, which its answer starts plan first or as given, also after a restart of
/// the Host. A harness offer recorded without it starts nothing and reads as expired.
/// </param>
public sealed record OfferMade(TurnId TurnId, string Question, string Explanation, IReadOnlyList<string> Choices, long? ElapsedMs = null, string? Origin = null, OfferedGoal? Goal = null) : EventPayload
{
    /// <summary>Value equality, the choices one by one.</summary>
    public bool Equals(OfferMade? other) =>
        other is not null
        && TurnId == other.TurnId
        && string.Equals(Question, other.Question, StringComparison.Ordinal)
        && string.Equals(Explanation, other.Explanation, StringComparison.Ordinal)
        && Same.Items(Choices, other.Choices)
        && ElapsedMs == other.ElapsedMs
        && string.Equals(Origin, other.Origin, StringComparison.Ordinal)
        && Equals(Goal, other.Goal);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(TurnId, Question, Choices.Count);
}

/// <summary>
/// <c>offer.answered</c>: the owner's next message answered the offer of turn <paramref name="OfferTurnId"/>, written in the batch that starts
/// turn <paramref name="TurnId"/>. <paramref name="Choice"/> is present only when the owner pressed one of the offer's buttons, and then the
/// message is that choice's text exactly; absent, the owner wrote a reply of their own. The model is given the message either way, as any
/// message of the owner's.
/// </summary>
/// <param name="OfferTurnId">The turn whose offer is answered.</param>
/// <param name="TurnId">The turn the answer starts.</param>
/// <param name="Choice">The index of the button pressed, from 0; absent for a reply the owner wrote.</param>
public sealed record OfferAnswered(TurnId OfferTurnId, TurnId TurnId, int? Choice = null) : EventPayload;

/// <summary>Who made an offer (plan first, schema 16); an offer without an origin is the model's.</summary>
public static class OfferOrigins
{
    /// <summary>The harness made the offer by its own rule, and no word of it is the model's.</summary>
    public const string Harness = "harness";
}

/// <summary>The bounds of an offer (the owner's decision card, 2026-12-10).</summary>
public static class OfferLimits
{
    /// <summary>The longest question, in UTF-16 units.</summary>
    public const int MaxQuestion = 140;

    /// <summary>The longest explanation, in UTF-16 units.</summary>
    public const int MaxExplanation = 280;

    /// <summary>The longest choice, in UTF-16 units.</summary>
    public const int MaxChoice = 40;

    /// <summary>The fewest choices.</summary>
    public const int MinChoices = 2;

    /// <summary>The most choices.</summary>
    public const int MaxChoices = 3;

    /// <summary>
    /// Why <paramref name="offer"/> is not one the harness may show, in a few words; null when it is: lengths and count within the bounds, one
    /// line each, no control or format character, no markup a button would show as other than it reads, and no two choices alike.
    /// </summary>
    public static string? Problem(OfferMade offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        if (offer.Choices is null || offer.Choices.Count is < MinChoices or > MaxChoices)
        {
            return $"an offer has {MinChoices} to {MaxChoices} choices";
        }

        if (offer.Origin is not (null or OfferOrigins.Harness))
        {
            return $"an offer's origin is absent or '{OfferOrigins.Harness}'";
        }

        if (offer.Goal is not null && offer.Origin is null)
        {
            return "only the harness's offer waits on a goal";
        }

        return Text(offer.Question, MaxQuestion, "the question")
            ?? Text(offer.Explanation, MaxExplanation, "the explanation")
            ?? offer.Choices.Select((choice, index) => Text(choice, MaxChoice, $"choice {index + 1}") ?? Markup(choice, index)).FirstOrDefault(static problem => problem is not null)
            ?? (offer.Choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() != offer.Choices.Count ? "two choices are alike" : null);
    }

    private static string? Text(string? text, int most, string what)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > most)
        {
            return $"{what} is 1 to {most} characters";
        }

        if (!string.Equals(text, text.Trim(), StringComparison.Ordinal))
        {
            return $"{what} starts or ends with a space";
        }

        // One line, and nothing a screen draws other than it reads: no control character, no direction mark, no zero-width one.
        return text.Any(static c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
            ? $"{what} holds a control or format character"
            : null;
    }

    /// <summary>A button shows its text as it is: Markdown's marks, a tag or a link would show as marks, so a choice holds none.</summary>
    private static string? Markup(string choice, int index) =>
        choice.IndexOfAny(['`', '*', '<', '>', '[', ']', '|', '\\']) >= 0 || choice.StartsWith('#') || choice.StartsWith('_') || choice.EndsWith('_')
            ? $"choice {index + 1} holds markup"
            : null;
}
