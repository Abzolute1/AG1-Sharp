namespace Ag1.Domain.Containment;

/// <summary>
/// How far a workspace grant has come (audit 2026-12-02, C7): the grant changes the access list of every file and folder
/// below the directory, which takes a while on a large tree, and it can be cancelled until it is verified.
/// </summary>
/// <param name="Stage">
/// <c>surveying</c> (the tree is counted and its hard-linked files found), <c>propagating</c> (the entries reach each
/// file and folder), <c>verifying</c> (a container proves the grant) or <c>done</c>.
/// </param>
/// <param name="Done">How many files and folders the propagation has reached.</param>
/// <param name="Total">How many there are, as counted before the propagation began.</param>
public sealed record GrantProgress(string Stage, long Done, long Total)
{
    /// <summary>The tree is counted and its hard-linked files found.</summary>
    public const string Surveying = "surveying";

    /// <summary>The entries reach each file and folder.</summary>
    public const string Propagating = "propagating";

    /// <summary>A container proves the grant.</summary>
    public const string Verifying = "verifying";

    /// <summary>The grant is in force.</summary>
    public const string Finished = "done";
}
