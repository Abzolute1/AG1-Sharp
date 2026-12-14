namespace Ag1.Kernel.Ultra;

/// <summary>One work item of an Ultra turn's plan (parallel subagents of 2026-12-03): what its builder was asked, its claims, and how its checks went.</summary>
/// <param name="number">Its number in the plan, from 1, in the order the parent gave the items.</param>
/// <param name="prompt">What its builder was asked.</param>
/// <param name="claims">The paths its builder may write.</param>
/// <param name="key">The idempotency key of the parent's call that built it first, by which its operation is found.</param>
internal sealed class UltraItem(int number, string prompt, IReadOnlyList<string> claims, Ag1.Domain.Primitives.Sha256Digest key)
{
    public int Number { get; } = number;

    public string Prompt { get; } = prompt;

    public IReadOnlyList<string> Claims { get; } = claims;

    public Ag1.Domain.Primitives.Sha256Digest Key { get; } = key;

    /// <summary>How often it was built: 1 for its first builder.</summary>
    public int Attempts { get; set; } = 1;

    public UltraItemState State { get; set; } = UltraItemState.Planned;

    /// <summary>What its last check found, or why it was not checked; null while nothing is known.</summary>
    public string? Finding { get; set; }

    /// <summary>The receipt of the check that passed, when it was verified.</summary>
    public string? Receipt { get; set; }

    /// <summary>The item in one line of the tail: its number, its claims, and where it stands.</summary>
    public string Line() => State switch
    {
        UltraItemState.Verified => $"item {Number} ({string.Join(", ", Claims)}): verified, its checks passed (receipt {Receipt})",
        UltraItemState.Planned => $"item {Number} ({string.Join(", ", Claims)}): being built",
        UltraItemState.Failed => $"item {Number} ({string.Join(", ", Claims)}): failed its check after {Attempts} attempts: {Finding}",
        UltraItemState.NotBuilt => $"item {Number} ({string.Join(", ", Claims)}): not built: {Finding}",
        _ => $"item {Number} ({string.Join(", ", Claims)}): not verified: {Finding}",
    };
}
