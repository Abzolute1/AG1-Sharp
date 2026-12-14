namespace Ag1.Domain.Containment;

/// <summary>Why a directory cannot be granted (design spec P2.4 contract 3 step 2 and contract 5).</summary>
public enum GrantRefusal
{
    /// <summary>Not a refusal.</summary>
    None = 0,

    /// <summary>The path does not name an existing directory.</summary>
    NotADirectory,

    /// <summary>The directory is the root of a volume.</summary>
    VolumeRoot,

    /// <summary>The directory is the user profile root or one of its ancestors.</summary>
    UserProfile,

    /// <summary>The directory is under the Windows, Program Files or ProgramData directories.</summary>
    SystemDirectory,

    /// <summary>The path is a UNC or device path.</summary>
    UncOrDevicePath,

    /// <summary>The directory is on a volume that is not NTFS.</summary>
    NotNtfs,

    /// <summary>The directory is a reparse point or is reached through one.</summary>
    ReparsePoint,

    /// <summary>The directory is inside an existing grant, or contains one.</summary>
    OverlapsExistingGrant,

    /// <summary>The directory is the AG1 Sharp data root, inside it, or contains it.</summary>
    DataRoot,

    /// <summary>The tree holds more entries than a grant may propagate to.</summary>
    TooLarge,

    /// <summary>A toolchain directory that is, or contains, a directory holding credentials.</summary>
    HoldsCredentials,

    /// <summary>The directory is the AG1 Sharp installation, inside it, or contains it (plan revision 19, row D-P4-31).</summary>
    Installation,

    /// <summary>
    /// The tree holds more hard-linked files than a grant protects one by one (audit 2026-12-02, C3): each gets an entry that
    /// keeps the write tier from changing it, since its other names may be outside the workspace.
    /// </summary>
    TooManyHardLinks,
}
