namespace Ag1.Contracts.Events;

/// <summary>Value equality for the lists inside payload records, which a record compares by reference otherwise.</summary>
internal static class Same
{
    /// <summary>Whether both lists are absent, or both are present with equal elements in the same order.</summary>
    public static bool Items<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right) =>
        left is null ? right is null : right is not null && left.SequenceEqual(right);
}
