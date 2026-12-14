namespace Ag1.Contracts.Ipc;

/// <summary>The request of <c>skill.show</c>, <c>skill.enable</c>, <c>skill.disable</c> and <c>skill.remove</c>.</summary>
/// <param name="Name">The skill's name.</param>
/// <param name="From">
/// Its source, <c>ag1</c>, <c>project</c> or <c>user</c>, when more than one skill has the name; for <c>skill.remove</c> it is always AG1's
/// store.
/// </param>
public sealed record SkillRefBody(string Name, string? From = null);

/// <summary>
/// The request of <c>skill.folders</c> (slice 6): which folders besides AG1's store skills are listed from. Each field left out stays as
/// it is.
/// </summary>
/// <param name="UserFolders">Whether the owner's own <c>~/.claude/skills</c> and <c>~/.agents/skills</c> are listed.</param>
/// <param name="Approve">A workspace whose <c>.claude/skills</c> and <c>.agents/skills</c> are to be listed, by full path.</param>
/// <param name="Withdraw">A workspace whose skill folders are no longer to be listed, by full path.</param>
public sealed record SkillFoldersBody(bool? UserFolders = null, string? Approve = null, string? Withdraw = null);

/// <summary>The request of <c>skill.install</c>.</summary>
/// <param name="Path">The skill's folder, which holds its <c>SKILL.md</c>, or the <c>SKILL.md</c> itself; an absolute path on this PC.</param>
/// <param name="Replace">Whether a skill of the same name in AG1's store is replaced; it is then no longer enabled until enabled again.</param>
public sealed record SkillInstallBody(string Path, bool? Replace = null);

/// <summary>The answer of <c>skill.list</c>, <c>skill.disable</c> and <c>skill.remove</c>: every skill, after the change.</summary>
/// <param name="Skills">Every skill, by name.</param>
/// <param name="Store">AG1's own folder of skills, where <c>skill.install</c> copies them.</param>
/// <param name="UserFolders">Whether the owner's own skill folders are listed.</param>
/// <param name="Projects">The workspaces whose skill folders are listed.</param>
/// <param name="Unlisted">The owner's own skill folders that exist and are not listed, each with how many folders it holds.</param>
public sealed record SkillListBody(IReadOnlyList<SkillSummaryBody> Skills, string Store, bool? UserFolders = null, IReadOnlyList<string>? Projects = null, IReadOnlyList<string>? Unlisted = null);

/// <summary>A skill as a list shows it.</summary>
/// <param name="Name">Its name; for an unusable folder, the folder's name.</param>
/// <param name="Description">What it does and when to use it; empty for an unusable folder.</param>
/// <param name="State">One of <c>enabled</c>, <c>disabled</c>, <c>changed</c> or <c>unusable</c> (<see cref="SkillMethods"/>).</param>
/// <param name="Source">Where it lives: <c>ag1</c> for AG1's own store, <c>project</c> for an approved workspace's folders, <c>user</c> for the owner's own.</param>
/// <param name="ModelInvocable">Whether the model is shown it.</param>
/// <param name="UserInvocable">Whether the owner may invoke it with <c>/name</c>.</param>
/// <param name="ArgumentHint">What the owner is shown as its arguments; null when it gives none.</param>
/// <param name="Problem">Why AG1 cannot use it, in plain words; null unless it is unusable.</param>
/// <param name="ChangedFiles">When it changed since it was enabled, the files that did, each with <c>(added)</c>, <c>(removed)</c> or <c>(changed)</c>.</param>
/// <param name="Note">What the owner should know besides its state, such as which skill of its name is the one enabled.</param>
public sealed record SkillSummaryBody(
    string Name,
    string Description,
    string State,
    string Source,
    bool ModelInvocable,
    bool UserInvocable,
    string? ArgumentHint = null,
    string? Problem = null,
    IReadOnlyList<string>? ChangedFiles = null,
    string? Note = null);

/// <summary>The answer of <c>skill.show</c>, <c>skill.install</c> and <c>skill.enable</c>.</summary>
/// <param name="Skill">The skill as a list shows it.</param>
/// <param name="Folder">Its folder on this PC.</param>
/// <param name="Files">Its files, by path below the folder.</param>
/// <param name="Notes">What AG1 took leniently or ignores, such as a field it does not act on.</param>
/// <param name="Digest">The digest of its folder now; null when it could not be read.</param>
/// <param name="Body">Its instructions, the Markdown after the front matter; null for an unusable folder.</param>
/// <param name="License">Its licence, as it states it.</param>
/// <param name="Compatibility">What it says it needs.</param>
/// <param name="Metadata">Its metadata, as it states it.</param>
public sealed record SkillShowBody(
    SkillSummaryBody Skill,
    string Folder,
    IReadOnlyList<SkillFileBody> Files,
    IReadOnlyList<string> Notes,
    string? Digest = null,
    string? Body = null,
    string? License = null,
    string? Compatibility = null,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>A file of a skill's folder.</summary>
/// <param name="Path">Its path below the folder, with forward slashes.</param>
/// <param name="Bytes">Its size.</param>
public sealed record SkillFileBody(string Path, long Bytes);
