namespace Ag1.Host.Skills;

/// <summary>A folder that holds skills, one in each of its folders (skills of 2026-12-10, slice 6).</summary>
/// <param name="Source">Where it is: <see cref="SkillSources.Store"/>, <see cref="SkillSources.Project"/> or <see cref="SkillSources.User"/>.</param>
/// <param name="Path">The folder.</param>
/// <param name="Workspace">For a project's folder, the workspace it belongs to; null otherwise.</param>
internal sealed record SkillRoot(string Source, string Path, string? Workspace);
