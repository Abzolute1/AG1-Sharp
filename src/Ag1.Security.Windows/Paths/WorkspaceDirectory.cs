using Ag1.Domain.Containment;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// A directory of the workspace held open for a walk (plan revision 59, design notes M3).
/// It was opened relative to its parent's handle and judged as every component is (PA-3 to PA-6); what is inside it is
/// listed through this handle and opened relative to it, and judged in turn. So a walk judges each component once,
/// and a directory renamed while it is held is still the one that was judged.
/// </summary>
public sealed class WorkspaceDirectory : IDisposable
{
    private readonly ComponentResolver _resolver;
    private readonly SafeFileHandle _handle;

    internal WorkspaceDirectory(ComponentResolver resolver, SafeFileHandle handle, string? path, ulong volumeSerial)
    {
        _resolver = resolver;
        _handle = handle;
        Path = path;
        VolumeSerial = volumeSerial;
    }

    /// <summary>The directory's workspace path, with <c>/</c> between components; null for the root.</summary>
    public string? Path { get; }

    /// <summary>
    /// The volume serial of the workspace root. Everything a walk counts is on it: a mount point is a reparse point,
    /// which a walk neither enters nor counts.
    /// </summary>
    public ulong VolumeSerial { get; }

    /// <summary>
    /// The entries, in ordinal name order, each with its file id; at most <see cref="WorkspaceHandle.MaxListEntries"/>.
    /// A file system that cannot list ids fails with <c>PathIoFailed</c>.
    /// </summary>
    public IReadOnlyList<WorkspaceEntry> List() => DirectoryListing.Read(_handle, WorkspaceHandle.MaxListEntries, Path ?? ".", ids: true);

    /// <summary>Opens the subdirectory <paramref name="name"/> relative to this one, and judges it.</summary>
    public WorkspaceDirectory OpenDirectory(string name)
    {
        WorkspacePath parsed = Child(name);
        SafeFileHandle directory = _resolver.OpenComponent(_handle, parsed, parsed.Components.Count - 1, ComponentResolver.DirectoryAccess, ComponentResolver.ShareAll, directory: true);
        return new WorkspaceDirectory(_resolver, directory, string.Join('/', parsed.Components), VolumeSerial);
    }

    /// <summary>Opens the file <paramref name="name"/> relative to this directory, judged, for reading with full sharing.</summary>
    public FileStream OpenRead(string name)
    {
        WorkspacePath parsed = Child(name);
        SafeFileHandle file = _resolver.OpenComponent(_handle, parsed, parsed.Components.Count - 1, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ, ComponentResolver.ShareAll, directory: false);
        try
        {
            return new FileStream(file, FileAccess.Read, bufferSize: 0);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose() => _handle.Dispose();

    /// <summary>The workspace path of a child, parsed and checked as every path is.</summary>
    private WorkspacePath Child(string name) => WorkspacePath.Parse(Path is null ? name : Path + "/" + name);
}
