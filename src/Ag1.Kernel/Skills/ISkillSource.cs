namespace Ag1.Kernel.Skills;

/// <summary>
/// Where a session's skills are read from (skills of 2026-12-10): the Host, which reads the skill's folder again at every look, so that
/// what is served is always what the owner enabled.
/// </summary>
public interface ISkillSource
{
    /// <summary>The skill named <paramref name="name"/> and its file <paramref name="file"/>, or its <c>SKILL.md</c> when that is null.</summary>
    SkillLookup Look(string name, string? file);
}
