namespace Ag1.Domain.Containment;

/// <summary>Why a model-supplied path is refused (design spec §7.7 PA-2, PA-4, PA-5, PA-6).</summary>
public enum PathRefusal
{
    /// <summary>Not a refusal.</summary>
    None = 0,

    /// <summary>The path is empty.</summary>
    Empty,

    /// <summary>The path starts with two separators: a UNC or device path.</summary>
    UncOrDevice,

    /// <summary>The path starts with a separator or a drive letter.</summary>
    Rooted,

    /// <summary>Two separators in a row, or a trailing separator.</summary>
    EmptyComponent,

    /// <summary>A <c>.</c> or <c>..</c> component.</summary>
    DotComponent,

    /// <summary>A colon: an alternate data stream.</summary>
    AlternateDataStream,

    /// <summary>One of <c>* ? " &lt; &gt; |</c>.</summary>
    ForbiddenCharacter,

    /// <summary>A character below U+0020.</summary>
    ControlCharacter,

    /// <summary>A component that ends in a space or a dot.</summary>
    TrailingDotOrSpace,

    /// <summary>A component whose stem is a reserved device name such as <c>CON</c> or <c>COM1</c>.</summary>
    DeviceName,

    /// <summary>A component longer than 255 UTF-16 units.</summary>
    ComponentTooLong,

    /// <summary>The path is longer than 32,000 UTF-16 units.</summary>
    TooLong,

    /// <summary>The path has more than 64 components.</summary>
    TooDeep,

    /// <summary>A component is a reparse point (symlink, junction, mount point, cloud placeholder).</summary>
    ReparsePoint,

    /// <summary>A component was opened through another name than its own, for example an 8.3 short name.</summary>
    Alias,

    /// <summary>The opened object is not under the workspace root.</summary>
    OutsideRoot,
}
