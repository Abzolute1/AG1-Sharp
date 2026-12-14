namespace Ag1.Host.Skills;

/// <summary>
/// <c>skills.json</c> in the data folder (skills of 2026-12-10): each enabled skill with the folder and files it was enabled with. The
/// Host alone writes it, only at the owner's word.
/// </summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Enabled">The enabled skills, by name.</param>
/// <param name="UserFolders">Whether the skills of the owner's own folders, <c>~/.claude/skills</c> and <c>~/.agents/skills</c>, are listed; off unless true.</param>
/// <param name="Projects">The workspaces whose <c>.claude/skills</c> and <c>.agents/skills</c> the owner approved, by full path.</param>
/// <param name="Withheld">The bundled skills the owner disabled, by name; every other bundled skill is served as AG1 shipped it.</param>
internal sealed record SkillsFileBody(int Version, IReadOnlyDictionary<string, EnabledSkill>? Enabled = null, bool? UserFolders = null, IReadOnlyList<string>? Projects = null, IReadOnlyList<string>? Withheld = null)
{
    /// <summary>The only version there is.</summary>
    public const int CurrentVersion = 1;
}
