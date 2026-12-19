namespace Ag1.Host.Mcp.Catalog;

/// <summary>A Node.js runtime available to an npm-backed MCP package.</summary>
/// <param name="Path">The absolute path of <c>node.exe</c>.</param>
/// <param name="Version">The version recorded in the executable, or null when Windows did not provide one.</param>
/// <param name="NpmCli">npm's CLI beside this Node installation, or null when it is not present.</param>
/// <param name="Contained">Whether the runtime's folder is open to sandboxes.</param>
internal sealed record NodeRuntime(string Path, Version? Version, string? NpmCli, bool Contained);
