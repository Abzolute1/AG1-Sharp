using Ag1.Security.Windows.Paths;

namespace Ag1.ToolHost.Revision;

/// <summary>One file a source walk counts.</summary>
/// <param name="Path">Its path relative to the workspace root, with <c>/</c> between its components.</param>
/// <param name="Entry">Its directory entry: size, last write and file id.</param>
/// <param name="VolumeSerial">The volume serial of the workspace root, which holds every file a walk counts.</param>
internal sealed record WalkedSource(string Path, WorkspaceEntry Entry, ulong VolumeSerial);
