using Ag1.Domain.Tools;

namespace Ag1.Domain.Ports;

/// <summary>
/// Receives a tool's output while it runs. The tool host is not read further until the returned task completes,
/// so a slow sink slows the tool down instead of filling memory (design spec §7.1 CO-5).
/// </summary>
public interface IToolOutputSink
{
    /// <summary>Takes the next chunk.</summary>
    ValueTask WriteAsync(ToolOutputChunk chunk, CancellationToken cancellationToken);
}
