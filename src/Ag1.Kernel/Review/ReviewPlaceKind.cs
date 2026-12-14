namespace Ag1.Kernel.Review;

/// <summary>Where a quote of a verdict stands (2026-12-10).</summary>
internal enum ReviewPlaceKind
{
    /// <summary>Not a place the review understands.</summary>
    Unknown = 0,

    /// <summary>The goal's own text, as the goal recorded it.</summary>
    Goal,

    /// <summary>The output of a command the reviewer ran in this review.</summary>
    Command,

    /// <summary>A file of the workspace, at a line.</summary>
    File,
}
