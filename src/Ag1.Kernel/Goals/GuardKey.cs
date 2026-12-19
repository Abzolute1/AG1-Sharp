using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Goals;

/// <summary>One watched call of the repetition guard: its tool, the digest of its arguments, and its target's revision.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Args">The SHA-256 of its canonical arguments.</param>
/// <param name="Target">The SHA-256 of its target file's identity, or the workspace's <c>stat</c> revision for a call with no file (R10, R12).</param>
/// <param name="IsFile">Whether the target is a file, whose successful change clears what was seen of it (B15).</param>
internal sealed record GuardKey(string Tool, Sha256Digest Args, Sha256Digest Target, bool IsFile)
{
    /// <summary>For a simple test command, the selected tests without presentation flags.</summary>
    public Sha256Digest? TestRun { get; init; }
}
