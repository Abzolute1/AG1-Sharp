using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The way back to a closed preview (row D-P8-117; the owner, 2026-12-05: "I pressed 'X' to hide it and no i don't see anywhere at all
/// where i can find the preview window again?"). The desk remembers, for each chat, the last page its pane showed, a model's or the
/// owner's, a board too; while the chat on screen has one, the top bar offers "Preview", which shows that page again as it was, or hides the
/// pane while it shows it. The close button only hides. What is remembered lasts for the app's run.
/// </summary>
public sealed partial class PreviewDesk
{
    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private string? _selected;

    /// <summary>Whether the chat on screen has a page the pane can show again: the top bar's "Preview" is offered.</summary>
    [ObservableProperty]
    public partial bool HasPreview { get; private set; }

    /// <summary>Whether the pane shows the page of the chat on screen now: "Preview" then hides it.</summary>
    [ObservableProperty]
    public partial bool PreviewShown { get; private set; }

    /// <summary>The chat on screen is <paramref name="sessionId"/>, or none: the offer follows it.</summary>
    public void Select(string? sessionId)
    {
        _selected = sessionId;
        _ui.Post(Offer);
    }

    /// <summary>
    /// Shows the last page of the chat on screen again, as it was: the same file at the same address, a board with its selection; null once
    /// it has loaded, or the words of why it did not. Nothing happens when the chat has no page. Called on the UI thread.
    /// </summary>
    public async Task<string?> ShowAgainAsync(CancellationToken cancellationToken)
    {
        if (_selected is not { } session || !_kept.TryGetValue(session, out Kept? kept))
        {
            return null;
        }

        if (_browser is not { } browser)
        {
            return PreviewWords.NoPane;
        }

        await LeaveBoardAsync().ConfigureAwait(true);
        string? selected = kept.Board?.State?.Selected;
        Begin(session, kept.Address, kept.Origin, kept.Key, kept.Name, kept.Board, kept.ReturnTo);
        _reselect = selected;
        return await browser.LoadAsync(kept.Address, cancellationToken).ConfigureAwait(true);
    }

    private void Remember(string session, Kept kept)
    {
        _kept[session] = kept;
        Offer();
    }

    private void Offer()
    {
        HasPreview = _selected is { } session && _kept.ContainsKey(session);
        PreviewShown = HasPreview && Page.IsOpen && string.Equals(Page.SessionId, _selected, StringComparison.Ordinal);
    }

    /// <summary>A page the pane showed for a chat: enough to show it again.</summary>
    private sealed record Kept(Uri Address, string Origin, string Key, string Name, PreviewBoard? Board, PreviewBoard? ReturnTo);
}
