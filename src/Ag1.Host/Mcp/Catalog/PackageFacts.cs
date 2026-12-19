namespace Ag1.Host.Mcp.Catalog;

/// <summary>What this PC has to install and run packages with (the owner's request of 2026-12-03).</summary>
/// <param name="Node">Node.js's <c>node.exe</c>; null when not found.</param>
/// <param name="NpmCli">npm's <c>npm-cli.js</c> beside it; null when not found.</param>
/// <param name="Uv">uv's <c>uv.exe</c>; null when not found.</param>
/// <param name="Docker">Docker's <c>docker.exe</c>; null when not found.</param>
/// <param name="NodeContained">Whether Node.js's folder is open to sandboxes (a toolchain grant).</param>
/// <param name="Root">The folder packages are installed into.</param>
/// <param name="RootContained">Whether that folder is open to sandboxes.</param>
/// <param name="NodeRuntimes">Every stable Node.js runtime AG1 found, in discovery order. Null preserves a test or composition's single <paramref name="Node"/>.</param>
internal sealed record PackageFacts(string? Node, string? NpmCli, string? Uv, string? Docker, bool NodeContained, string Root, bool RootContained, IReadOnlyList<NodeRuntime>? NodeRuntimes = null)
{
    /// <summary>The discovered runtimes, or the legacy primary runtime when a test gives just that one.</summary>
    public IReadOnlyList<NodeRuntime> Runtimes => NodeRuntimes is { Count: > 0 }
        ? NodeRuntimes
        : Node is null ? [] : [new NodeRuntime(Node, Version: null, NpmCli, NodeContained)];
}
