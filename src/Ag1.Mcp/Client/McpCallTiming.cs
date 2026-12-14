using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Client;

/// <summary>
/// How long one call may take (audit 2026-12-02 T3, T10): <paramref name="Idle"/> without word from the server, which each of its
/// progress notifications for the call starts again, and <paramref name="Max"/> in all, progress or not.
/// </summary>
/// <param name="Idle">The longest silence; at most <paramref name="Max"/>.</param>
/// <param name="Max">The longest call; at most <see cref="McpLimits.MaxCallTimeout"/>.</param>
public sealed record McpCallTiming(TimeSpan Idle, TimeSpan Max)
{
    /// <summary>The timing of a call whose server's registration says nothing.</summary>
    public static McpCallTiming Default { get; } = new(McpLimits.DefaultCallIdle, McpLimits.DefaultCallMax);

    /// <summary>One limit for both: a handshake, a page of the catalog, a ping.</summary>
    public static McpCallTiming Fixed(TimeSpan limit) => new(limit, limit);

    /// <summary>Why this timing cannot be used, or null when it can.</summary>
    public string? Refusal() =>
        Idle <= TimeSpan.Zero || Idle > Max || Max > McpLimits.MaxCallTimeout
            ? "A call's idle limit is more than 0 and at most its maximum, and its maximum at most 1 hour."
            : null;
}
