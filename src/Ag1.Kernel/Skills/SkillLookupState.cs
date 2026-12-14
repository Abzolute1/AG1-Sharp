namespace Ag1.Kernel.Skills;

/// <summary>What the Host found when a skill was asked for (skills of 2026-12-10).</summary>
public enum SkillLookupState
{
    /// <summary>Enabled, its folder as it was then, and the file there: it is served.</summary>
    Served,

    /// <summary>No skill has the name.</summary>
    Unknown,

    /// <summary>It is installed and the owner has not enabled it.</summary>
    Disabled,

    /// <summary>Its folder changed after the owner enabled it.</summary>
    Changed,

    /// <summary>Only the owner may invoke it; the model is not shown it.</summary>
    OwnerOnly,

    /// <summary>Its folder is not a skill AG1 can use.</summary>
    Unusable,

    /// <summary>The skill is served and has no such file.</summary>
    NoFile,
}
