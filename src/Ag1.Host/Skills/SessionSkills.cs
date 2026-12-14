using Ag1.Domain.Ids;
using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>
/// The skills as one session's turns find them (skills of 2026-12-10): served as <see cref="SkillShelfSource"/> serves them, and with the
/// instructions of each, the skill's whole folder staged for the session's sandbox (<see cref="SkillStaging"/>). One per session, so that
/// two turns' shelves of the same skills are equal. A project's skill is given only to a session of its workspace.
/// </summary>
internal sealed class SessionSkills(SkillShelfSource shared, SessionId session, string? workspace) : ISkillSource
{
    /// <summary>The workspace the session works in, by full path; null when it is not known, and then no project's skill is given.</summary>
    public string? Workspace { get; } = workspace is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));

    /// <summary>The shelf of the skills served now, read through this source.</summary>
    public SkillShelf Shelf() => shared.Shelf(this, Workspace);

    /// <inheritdoc />
    public SkillLookup Look(string name, string? file) => shared.Served(name, file, owner: false, session);
}
