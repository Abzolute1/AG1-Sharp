namespace Ag1.Domain.Preview;

/// <summary>
/// What the preview pane answered to one action (design spec P9.0, plan revision 167): its words for the model, which are the page's
/// and so untrusted, the origin the page was read from, and the requests of the page the pane refused since the last action.
/// </summary>
/// <param name="Text">What the model is shown.</param>
/// <param name="Origin">The origin of the page read, such as <c>http://127.0.0.1:53121</c>; null when no page was read.</param>
/// <param name="Blocked">The page's requests the pane refused since the last answer, at most <see cref="MaxBlocked"/>.</param>
public sealed record PreviewAnswer(string Text, string? Origin, IReadOnlyList<PreviewBlocked> Blocked)
{
    /// <summary>The most refused requests one answer carries; the journal records each.</summary>
    public const int MaxBlocked = 32;

    /// <summary>For <c>picture</c>: the picture taken, stored once in the blob store; null for every other action.</summary>
    public PreviewPicture? Picture { get; init; }
}
