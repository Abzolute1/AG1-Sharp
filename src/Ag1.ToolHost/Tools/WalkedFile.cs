using Ag1.Security.Windows.Paths;

namespace Ag1.ToolHost.Tools;

/// <summary>A file found by walking a directory tree of the workspace.</summary>
/// <param name="RelativePath">Its path below the directory the walk started in, with <c>/</c> between components.</param>
/// <param name="WorkspacePath">Its path below the workspace root, with <c>/</c> between components.</param>
/// <param name="Entry">Its directory entry.</param>
internal sealed record WalkedFile(string RelativePath, string WorkspacePath, WorkspaceEntry Entry);
