namespace Ag1.Domain.Tools;

/// <summary>
/// A piece of one of a tool's output streams (design spec §7.5 <c>tool.output</c>). Bulk content — command
/// output, a diff, the image of a file before it was replaced — never travels inside a receipt; it arrives as
/// chunks and the receipt names each stream's length and digest.
/// </summary>
/// <param name="Stream">The stream's name.</param>
/// <param name="Data">At most <see cref="MaxBytes"/> bytes.</param>
/// <param name="Seq">The chunk's number within the call, from 0, without gaps across all streams.</param>
public sealed record ToolOutputChunk(string Stream, ReadOnlyMemory<byte> Data, long Seq)
{
    /// <summary>The most one chunk may carry: 64 KiB (§7.1 CO-5).</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The shared limit for the command producer and the Host's redaction buffer.</summary>
    public const int MaxCommandBytes = 8 * 1024 * 1024;
}
