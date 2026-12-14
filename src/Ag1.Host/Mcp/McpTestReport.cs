using Ag1.Domain.Errors;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>What a test of a registered server found (audit 2026-12-02, item 7).</summary>
/// <param name="Name">The server's name.</param>
/// <param name="Definition">Its definition, or null when it could not be read.</param>
/// <param name="Server">What it said of itself, and the revision agreed; null when the handshake failed.</param>
/// <param name="Tools">Its tools and how each stands; empty when they were not listed.</param>
/// <param name="StartTime">How long the start and handshake took.</param>
/// <param name="ListTime">How long the listing took.</param>
/// <param name="Stderr">What it wrote on stderr, redacted.</param>
/// <param name="FailedAt">The step that failed, or null.</param>
/// <param name="Failure">Why, or null.</param>
internal sealed record McpTestReport(
    string Name,
    McpServerDefinition? Definition,
    McpServerInfo? Server,
    IReadOnlyList<McpListedTool> Tools,
    TimeSpan StartTime,
    TimeSpan ListTime,
    string Stderr,
    string? FailedAt,
    Ag1Exception? Failure)
{
    /// <summary>A test that failed at <paramref name="step"/>.</summary>
    public static McpTestReport Failed(string name, string step, Ag1Exception failure) =>
        new(name, null, null, [], TimeSpan.Zero, TimeSpan.Zero, string.Empty, step, failure);
}
