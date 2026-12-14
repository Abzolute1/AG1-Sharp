namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One site of a web step as its row shows it (2026-12-03, the live site icons): the site as a source (its host, its icon's pixels
/// once they arrived, its letter until then) and how far the step's contact with it is: <c>searching</c>, <c>reading</c>,
/// <c>read</c> or <c>failed</c>, as the Host's <c>web.site</c> events say; <c>read</c> for a step that ended.
/// </summary>
/// <param name="Site">The site, as a source the round mark draws.</param>
/// <param name="State">How far the contact is.</param>
public sealed record SiteMark(SourceItem Site, string State)
{
    /// <summary>Whether the site could not be reached or refused: its mark is drawn quieter.</summary>
    public bool Failed => string.Equals(State, Ag1.Contracts.Ipc.WebSiteStates.Failed, StringComparison.Ordinal);

    /// <summary>Whether the contact is under way.</summary>
    public bool Busy => State is Ag1.Contracts.Ipc.WebSiteStates.Searching or Ag1.Contracts.Ipc.WebSiteStates.Reading;
}
