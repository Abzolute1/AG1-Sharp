namespace Ag1.Contracts.Events;

/// <summary>Compares the optional folder lists of the grant records element by element.</summary>
internal static class FolderLists
{
    /// <summary>Whether both are absent, or both hold the same folders in the same order.</summary>
    public static bool Same(IReadOnlyList<string>? first, IReadOnlyList<string>? second) =>
        first is null ? second is null : second is not null && first.SequenceEqual(second, StringComparer.Ordinal);
}
