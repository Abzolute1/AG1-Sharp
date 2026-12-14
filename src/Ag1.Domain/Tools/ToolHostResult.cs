using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tools;

/// <summary>What a tool host answered (design spec §7.5 <c>tool.result</c>).</summary>
/// <param name="Status">How the execution ended.</param>
/// <param name="ExitCode">The exit code of the command, when the tool ran one to its end.</param>
/// <param name="Receipt">The receipt as AG1-CJ1 bytes.</param>
/// <param name="ResultDigest">The SHA-256 of <paramref name="Receipt"/>, as the tool host computed it.</param>
public sealed record ToolHostResult(ToolStatus Status, int? ExitCode, ReadOnlyMemory<byte> Receipt, Sha256Digest ResultDigest);
