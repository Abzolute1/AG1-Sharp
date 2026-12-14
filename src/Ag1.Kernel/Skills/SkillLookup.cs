namespace Ag1.Kernel.Skills;

/// <summary>
/// What the Host found for a skill and, when it is served, the bytes of the file asked for, as they were hashed against the digest the
/// owner enabled it with (skills of 2026-12-10).
/// </summary>
/// <param name="State">What was found.</param>
/// <param name="Name">The skill asked for.</param>
public sealed record SkillLookup(SkillLookupState State, string Name)
{
    /// <summary>The file asked for below its folder; null for its <c>SKILL.md</c>.</summary>
    public string? File { get; init; }

    /// <summary>The digest of its folder; null when it is not served.</summary>
    public string? Digest { get; init; }

    /// <summary>Where it lives: <c>ag1</c> for AG1's own store.</summary>
    public string From { get; init; } = "ag1";

    /// <summary>The file's bytes; empty when it is not served.</summary>
    public ReadOnlyMemory<byte> Bytes { get; init; }

    /// <summary>Its files below its folder, but its <c>SKILL.md</c>.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>
    /// Where the skill's whole folder is inside the sandbox for this session, which <c>${CLAUDE_SKILL_DIR}</c> becomes; null when it was
    /// not staged.
    /// </summary>
    public string? Directory { get; init; }

    /// <summary>Why it cannot be used, for <see cref="SkillLookupState.Unusable"/>.</summary>
    public string? Problem { get; init; }
}
