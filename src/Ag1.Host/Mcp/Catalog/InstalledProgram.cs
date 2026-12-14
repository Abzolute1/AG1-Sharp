namespace Ag1.Host.Mcp.Catalog;

/// <summary>How an installed package is started.</summary>
/// <param name="Executable">The program: Node.js, the package's own, or Docker.</param>
/// <param name="Arguments">Its arguments.</param>
/// <param name="Folder">Where the package was installed; null for an image, which Docker keeps.</param>
internal sealed record InstalledProgram(string Executable, IReadOnlyList<string> Arguments, string? Folder);
