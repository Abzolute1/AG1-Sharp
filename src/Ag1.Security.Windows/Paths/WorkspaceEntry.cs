namespace Ag1.Security.Windows.Paths;

/// <summary>One entry of a workspace directory listing.</summary>
/// <param name="Name">The entry's name.</param>
/// <param name="IsDirectory">Whether it is a directory.</param>
/// <param name="IsReparsePoint">Whether it is a symlink, junction or other reparse point. Such an entry is listed but can never be opened.</param>
/// <param name="Length">The size in bytes; 0 for a directory.</param>
/// <param name="LastWriteTime">When it was last written, as the file system records it (100 ns intervals since 1601).</param>
/// <param name="FileId">Its 128-bit file id, when the listing was asked for ids (<see cref="WorkspaceDirectory.List"/>); otherwise 0.</param>
public sealed record WorkspaceEntry(string Name, bool IsDirectory, bool IsReparsePoint, long Length, long LastWriteTime = 0, UInt128 FileId = default);
