using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The decision cards of one conversation (the owner, 2026-12-10): which one, if any, shows its buttons, and the press of one. Only the
/// latest turn's unanswered offer is live, and only while nothing runs; a message sent, pressed or typed, takes every button away at once,
/// before the Host has read it. Nothing here touches the message box: it stays as it is, and the composer's placeholder only says that a
/// reply of the owner's own is welcome (<see cref="HasLive"/>).
/// </summary>
public sealed partial class OfferCards : ObservableObject
{
    /// <summary>Whether a card shows its buttons now.</summary>
    [ObservableProperty]
    public partial bool HasLive { get; private set; }

    /// <summary>The card that shows its buttons now; null when none does.</summary>
    public OfferBlock? Live { get; private set; }

    /// <summary>How a pressed reply is sent: as the owner's message, with which reply of which offer it was.</summary>
    internal Func<string, PromptOfferBody, Task>? Send { get; set; }

    /// <summary>The last press's send, once begun; done at once until then.</summary>
    internal Task Sending { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Decides again which card is live, from <paramref name="turns"/>, oldest first, and whether a turn of the session runs: the last
    /// turn's offer, when it is ended, unanswered, and <paramref name="running"/> is false; none otherwise.
    /// </summary>
    public void Settle(IReadOnlyList<TurnViewModel> turns, bool running)
    {
        ArgumentNullException.ThrowIfNull(turns);
        OfferBlock? live = !running && turns.Count > 0 && !turns[^1].IsOpen
            ? turns[^1].Blocks.OfType<OfferBlock>().LastOrDefault(static card => card.IsOpenOffer)
            : null;
        foreach (OfferBlock card in turns.SelectMany(static turn => turn.Blocks.OfType<OfferBlock>()))
        {
            card.Attach(this);
            card.IsLive = ReferenceEquals(card, live);
        }

        Live = live;
        HasLive = live is not null;
    }

    /// <summary>Takes every button away: a message is on its way.</summary>
    internal void Close()
    {
        if (Live is { } live)
        {
            live.IsLive = false;
        }

        Live = null;
        HasLive = false;
    }

    /// <summary>Sends reply <paramref name="index"/> of the live <paramref name="card"/> as the owner's message, once.</summary>
    internal void Choose(OfferBlock card, int index)
    {
        if (!ReferenceEquals(card, Live) || Send is not { } send)
        {
            return;
        }

        string text = card.Choices[index].Text;
        Close();
        Sending = send(text, new PromptOfferBody(TurnId.Parse(card.TurnId), index));
    }
}
