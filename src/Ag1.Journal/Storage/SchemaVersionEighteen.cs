namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 18 (owner memory of 2026-12-12): the owner's own write of a memory document, <c>memory.written</c> on the policy
/// stream with no operation, which may also remove entries from the document for good. No event type and no table is added, so its
/// migration is the stamp alone; the version makes a build that knows no owner write refuse the journal by its version instead of failing on
/// an event. Kept apart from <see cref="JournalSchema"/>, which stamps it after version 17.
/// </summary>
internal static class SchemaVersionEighteen
{
    /// <summary>The event whose new form this version admits.</summary>
    public static IReadOnlyList<string> Events { get; } = ["memory.written"];
}
