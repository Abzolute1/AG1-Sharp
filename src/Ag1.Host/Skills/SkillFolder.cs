using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>
/// A skill's folder as one read saw it (skills of 2026-12-10): its files with their digests, the folder's digest, the bytes of its
/// <c>SKILL.md</c> as they were hashed, and the skill they hold; or why AG1 cannot use it. What is served is what was hashed, never a
/// second read of the file.
/// </summary>
/// <param name="Path">The folder.</param>
/// <param name="Files">Its files, by path below it; empty when it could not be read.</param>
/// <param name="Digest">The folder's digest; null when it could not be read.</param>
/// <param name="Skill">The skill its <c>SKILL.md</c> holds; null when AG1 cannot use it.</param>
/// <param name="Problem">Why AG1 cannot use it, in plain words; null when it can.</param>
internal sealed record SkillFolder(string Path, IReadOnlyList<SkillFile> Files, string? Digest, SkillDocument? Skill, string? Problem)
{
    /// <summary>The bytes of its <c>SKILL.md</c> as they were hashed; empty when it has none.</summary>
    public ReadOnlyMemory<byte> Main { get; init; }

    /// <summary>The folder's own name.</summary>
    public string FolderName => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));

    /// <summary>The name it is known by: its skill's name, or its folder's when it holds none.</summary>
    public string Name => Skill?.Name ?? FolderName;
}
