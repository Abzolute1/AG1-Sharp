namespace Ag1.Contracts.Ipc;

/// <summary>
/// The methods of skills (2026-12-10): folders of instructions, each with a <c>SKILL.md</c>, that the owner installs into AG1's own store
/// and enables; a model is shown the enabled ones and reads one when it fits. What reads is open to <c>automation</c>; what installs,
/// enables, disables or removes a skill is owner only. A skill is enabled with the digest of its folder as it is then, and is served
/// only while its folder still has that digest.
/// </summary>
public static class SkillMethods
{
    /// <summary>Every skill AG1 knows of, with its state.</summary>
    public const string List = "skill.list";

    /// <summary>One skill in full: its fields, its files, what AG1 noticed, and, when it changed since it was enabled, which files did.</summary>
    public const string Show = "skill.show";

    /// <summary>Owner only: copies a skill's folder into AG1's store; it is not enabled until the owner enables it.</summary>
    public const string Install = "skill.install";

    /// <summary>Owner only: enables a skill as its folder is now.</summary>
    public const string Enable = "skill.enable";

    /// <summary>Owner only: disables a skill; its folder stays.</summary>
    public const string Disable = "skill.disable";

    /// <summary>Owner only: deletes a skill from AG1's store.</summary>
    public const string Remove = "skill.remove";

    /// <summary>
    /// Owner only: which folders besides AG1's store skills are listed from, the owner's own (off until turned on) and approved workspaces'
    /// (slice 6); a skill of any of them is served only once enabled, like any other.
    /// </summary>
    public const string Folders = "skill.folders";

    /// <summary>A skill that is enabled and whose folder is as it was then: it is served.</summary>
    public const string Enabled = "enabled";

    /// <summary>A skill the owner has not enabled, or disabled.</summary>
    public const string Disabled = "disabled";

    /// <summary>A skill whose folder changed after it was enabled: it is not served until the owner enables it again.</summary>
    public const string Changed = "changed";

    /// <summary>A folder AG1 cannot use as a skill: its problem says why.</summary>
    public const string Unusable = "unusable";

    /// <summary>The source of a skill AG1 ships, which a list names; such a skill is not enabled again when changed, but reinstalled.</summary>
    public const string Bundled = "bundled";

    /// <summary>Every method of this family.</summary>
    public static IReadOnlyList<string> All { get; } = [List, Show, Install, Enable, Disable, Remove, Folders];

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } = [Install, Enable, Disable, Remove, Folders];
}
