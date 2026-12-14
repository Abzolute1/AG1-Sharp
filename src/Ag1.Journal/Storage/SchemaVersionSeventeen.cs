namespace Ag1.Journal.Storage;

/// <summary>
/// Journal schema version 17 (skills of 2026-12-10): what a session was given of the owner's skills, <c>skill.loaded</c>, and which
/// skills the harness said apply to a request, <c>skill.suggested</c>. No table changes, so its migration is the stamp alone; the version
/// makes a build that knows neither event refuse the journal by its version instead of failing on an event. Kept apart from
/// <see cref="JournalSchema"/>, which stamps it after version 16.
/// </summary>
internal static class SchemaVersionSeventeen
{
    /// <summary>The events this version admits.</summary>
    public static IReadOnlyList<string> Events { get; } = ["skill.loaded", "skill.suggested"];
}
