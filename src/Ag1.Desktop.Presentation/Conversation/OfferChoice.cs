namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>One reply of a decision card (2026-12-10): a button whose words are exactly what it sends.</summary>
public sealed class OfferChoice
{
    private readonly OfferBlock _card;

    internal OfferChoice(OfferBlock card, int index, string text)
    {
        _card = card;
        Index = index;
        Text = text;
        AutomationId = card.AutomationId + "." + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Its place among the replies, from 0; the first is the recommended one.</summary>
    public int Index { get; }

    /// <summary>The words it sends, which it shows whole.</summary>
    public string Text { get; }

    /// <summary>Whether it is the recommended reply, the filled button.</summary>
    public bool IsRecommended => Index == 0;

    /// <summary>The automation id of the button.</summary>
    public string AutomationId { get; }

    /// <summary>What a screen reader says for the button.</summary>
    public string AutomationName => "Reply: " + Text;

    /// <summary>Presses it: sends its words as the owner's message, when its card is live.</summary>
    public void Choose() => _card.Choose(Index);
}
