namespace Ag1.Host.Sessions;

/// <summary>The owner's labels of one session: its own title, pinned, archived, and when it was deleted.</summary>
/// <param name="Title">Its own title; null for the one its first prompt gives it.</param>
/// <param name="Pinned">Whether it is pinned.</param>
/// <param name="Archived">Whether it is archived.</param>
/// <param name="DeletedUtc">When it was deleted; null while it is not.</param>
internal sealed record SessionLabel(string? Title = null, bool Pinned = false, bool Archived = false, DateTimeOffset? DeletedUtc = null)
{
    /// <summary>Whether the label says nothing, so that it need not be kept.</summary>
    public bool SaysNothing() => Title is null && !Pinned && !Archived && DeletedUtc is null;
}
