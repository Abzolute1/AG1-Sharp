using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The decision card (the owner, 2026-12-10): the replies offered for the question that ended a turn, as its last block, so it sits at the
/// transcript's end above the message box. A quiet box with the explanation, the question under it, and while it is the latest offer and
/// nothing runs (<see cref="IsLive"/>) a row of buttons, the recommended reply first. A button is a shortcut and nothing more: it sends
/// exactly its words as the owner's message, as typing them would. The message box is never held back by the card: a message of the
/// owner's own answers it just as well, and then the card stays as text, without buttons. Every word is the model's, shown as text, but
/// for the card AG1 makes by its own rule (the offer to plan a large goal first, 2026-12-11), which says so in a quiet line
/// (<see cref="Mark"/>).
/// </summary>
public sealed partial class OfferBlock : TranscriptBlock
{
    private OfferCards? _cards;

    internal OfferBlock(string turnId)
        : base(turnId, "offer")
    {
        AutomationId = "conversation.offer." + turnId;
    }

    /// <summary>The question.</summary>
    [ObservableProperty]
    public partial string Question { get; private set; } = string.Empty;

    /// <summary>One or two sentences that say what each reply leads to, in the card's quiet box.</summary>
    [ObservableProperty]
    public partial string Explanation { get; private set; } = string.Empty;

    /// <summary>Whether the question shows: not when it is the closing sentence of the answer just above (<see cref="OfferEcho"/>).</summary>
    [ObservableProperty]
    public partial bool ShowsQuestion { get; private set; } = true;

    /// <summary>Whether the quiet box shows: not when the end of the answer just above holds its words already (<see cref="OfferEcho"/>).</summary>
    [ObservableProperty]
    public partial bool ShowsExplanation { get; private set; } = true;

    /// <summary>The replies, the recommended one first; each is the exact text its button sends.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OfferChoice> Choices { get; private set; } = [];

    /// <summary>What became of the offer: one of <see cref="OfferStates"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(HasLine), nameof(IsOpenOffer))]
    public partial string State { get; private set; } = OfferStates.Open;

    /// <summary>
    /// The quiet line over a card AG1 made by its own rule rather than the model (2026-12-11); empty for the model's cards, which show none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMark))]
    public partial string Mark { get; private set; } = string.Empty;

    /// <summary>Whether <see cref="Mark"/> shows.</summary>
    public bool HasMark => Mark.Length > 0;

    /// <summary>The index of the reply chosen, when one was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line))]
    public partial int? Chosen { get; private set; }

    /// <summary>
    /// Whether its buttons show: it is the latest turn's offer, unanswered, and nothing runs. Only the latest unanswered offer of the
    /// conversation is live, and none once the owner has pressed a reply or sent a message.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(HasLine))]
    public partial bool IsLive { get; internal set; }

    /// <summary>Whether no message of the owner's has followed it yet.</summary>
    public bool IsOpenOffer => string.Equals(State, OfferStates.Open, StringComparison.Ordinal);

    /// <summary>
    /// The quiet line under the question once it has no buttons: which reply was chosen, that the owner answered in their own words, or
    /// the replies that were offered; empty while its buttons show.
    /// </summary>
    public string Line => IsLive ? string.Empty
        : State switch
        {
            OfferStates.Chosen when Chosen is { } chosen && chosen < Choices.Count => "You chose “" + Choices[chosen].Text + "”.",
            OfferStates.Replied => "You answered in your own words.",
            OfferStates.Expired => "This suggestion can no longer start its goal. Start the goal again.",
            _ => "Replies offered: " + string.Join(" · ", Choices.Select(static choice => choice.Text)),
        };

    /// <summary>Whether <see cref="Line"/> shows.</summary>
    public bool HasLine => Line.Length > 0;

    /// <summary>The automation id of the card.</summary>
    public string AutomationId { get; }

    /// <summary>What a screen reader says for the card.</summary>
    public string AutomationName => "Decision: " + Question;

    /// <summary>Presses reply <paramref name="index"/>: sends its words as the owner's message, when the card is live; nothing otherwise.</summary>
    public void Choose(int index)
    {
        if (IsLive && index >= 0 && index < Choices.Count && _cards is { } cards)
        {
            cards.Choose(this, index);
        }
    }

    /// <summary>Shows what the Host read of the offer, made for <paramref name="answer"/>, the text that ended the turn.</summary>
    internal void Show(ConversationOfferBody offer, string answer)
    {
        ShowsQuestion = !OfferEcho.RepeatsQuestion(answer, offer.Question);
        ShowsExplanation = !OfferEcho.RepeatsExplanation(answer, offer.Explanation);
        if (Choices.Count == 0 || !Choices.Select(static choice => choice.Text).SequenceEqual(offer.Choices, StringComparer.Ordinal))
        {
            Choices = [.. offer.Choices.Select((text, index) => new OfferChoice(this, index, text))];
        }

        Question = offer.Question;
        Explanation = offer.Explanation;
        Chosen = offer.Chosen;
        State = offer.State;
        Mark = offer.Origin is null ? string.Empty : "Suggested by AG1, not by the model";
        OnPropertyChanged(nameof(AutomationName));
    }

    /// <summary>Joins the card to the conversation's cards, through which a press is sent.</summary>
    internal void Attach(OfferCards cards) => _cards = cards;
}
