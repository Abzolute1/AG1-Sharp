namespace Ag1.ToolHost.Revision;

/// <summary>How much a source revision certifies (P4.4 contract 9): at most this many files and bytes of them.</summary>
/// <param name="Files">The most files that are not ignored.</param>
/// <param name="Bytes">The most bytes of their content, for a revision that reads it.</param>
internal sealed record SourceLimits(int Files, long Bytes)
{
    /// <summary>The contract's limits: 200,000 files and 2 GiB.</summary>
    public static SourceLimits Contract { get; } = new(200_000, 2L * 1024 * 1024 * 1024);
}
