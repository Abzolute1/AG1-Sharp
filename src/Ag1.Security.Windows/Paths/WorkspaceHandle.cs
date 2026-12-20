using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Microsoft.Win32.SafeHandles;
using Windows.Wdk.Storage.FileSystem;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// All model-directed file access to one workspace (design spec §7.7). The root is opened once and its
/// identity checked against the grant; every path is then resolved one component at a time relative to a handle,
/// never following a link, so no rename or junction swap between check and use can lead outside the root.
/// </summary>
public sealed class WorkspaceHandle : IDisposable
{
    /// <summary>The largest file one read returns (PA-8).</summary>
    public const int MaxReadBytes = 8 * 1024 * 1024;

    /// <summary>The largest content one write accepts (PA-8).</summary>
    public const int MaxWriteBytes = 8 * 1024 * 1024;

    /// <summary>The most entries one listing returns (PA-8).</summary>
    public const int MaxListEntries = 10_000;

    /// <summary>The deepest a recursive walk built on this handle may go (PA-8).</summary>
    public const int MaxRecursionDepth = 32;

    private readonly SafeFileHandle _root;
    private readonly ComponentResolver _resolver;
    private readonly IRandomSource _random;

    private WorkspaceHandle(SafeFileHandle root, WorkspaceGrant grant, IRandomSource random)
    {
        _root = root;
        _resolver = new ComponentResolver(root, grant);
        RootPath = _resolver.FinalPath(root);
        _random = random;
    }

    /// <summary>The verified root path used for messages and as the working directory for child commands.</summary>
    public string RootPath { get; }

    /// <summary>Opens the root of a granted workspace and proves it is the directory that was granted (PA-1).</summary>
    /// <exception cref="WorkspacePathException"><see cref="ErrorCodes.WorkspaceIdentityMismatch"/> when another directory now has that path.</exception>
    public static WorkspaceHandle Open(WorkspaceGrant grant, IRandomSource random)
    {
        SafeFileHandle root = NtFile.OpenDirectoryByPath(grant.RootPath);
        try
        {
            (ulong volume, UInt128 fileId) = NtFile.Identity(root);
            if (volume != grant.VolumeSerial || fileId != grant.FileId || NtFile.IsReparsePoint(root))
            {
                throw new WorkspacePathException(ErrorCodes.WorkspaceIdentityMismatch, $"'{grant.RootPath}' is not the directory that was granted as workspace {grant.WorkspaceId}.");
            }

            return new WorkspaceHandle(root, grant, random);
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    /// <summary>Reads a whole file of at most <see cref="MaxReadBytes"/>.</summary>
    public byte[] ReadAllBytes(string path)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);

        // Full sharing: a read never makes another program's write fail, and a file that was renamed into place
        // an instant ago is still held open by its writer.
        using SafeFileHandle file = _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ, ComponentResolver.ShareAll, directory: false);
        return ReadAll(file, parsed);
    }

    /// <summary>
    /// Opens a file for reading at the caller's own pace, for files larger than one read returns. The handle was
    /// resolved like every other, so it stays the same file whatever is renamed while it is read.
    /// </summary>
    public FileStream OpenRead(string path)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        SafeFileHandle file = _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ, ComponentResolver.ShareAll, directory: false);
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

    /// <summary>
    /// The final path of a directory of the workspace, for use as the working directory of a contained child;
    /// <paramref name="path"/> null names the root. The directory is resolved like every other path, and the
    /// child can reach nothing its tier does not let it reach wherever it starts.
    /// </summary>
    public string DirectoryPath(string? path)
    {
        if (path is null)
        {
            return RootPath;
        }

        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        using SafeFileHandle directory = _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, ComponentResolver.DirectoryAccess, ComponentResolver.ShareAll, directory: true);
        return _resolver.FinalPath(directory);
    }

    /// <summary>The digest of a file's content, or null when the file does not exist.</summary>
    public Sha256Digest? DigestOf(string path)
    {
        try
        {
            return Sha256Digest.Compute(ReadAllBytes(path));
        }
        catch (WorkspacePathException error) when (error.Code == ErrorCodes.PathNotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// The volume serial number and 128-bit file id of a file (P4.4 contract 9, the stat revision; plan revision 39,
    /// V4). The file is opened for its attributes only, resolved like every other path, so a file locked against
    /// reading still has one.
    /// </summary>
    public (ulong VolumeSerial, UInt128 FileId) IdentityOf(string path)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        using SafeFileHandle file = _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, ComponentResolver.ShareAll, directory: false);
        return NtFile.Identity(file);
    }

    /// <summary>
    /// A file's identity for the repetition guard (P4.4 contract 12; plan revision 47, R10):
    /// <c>volume serial:file id:size:last write:change time</c>, the serial and id in lower-case hex, the times in
    /// 100 ns intervals since 1601; null when the path names no file (nothing, or a directory). The file is opened for
    /// its attributes only, resolved like every other path.
    /// </summary>
    public string? FileIdentityOf(string path)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        try
        {
            using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
            using SafeFileHandle file = _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, ComponentResolver.ShareAll, directory: false);
            (ulong volume, UInt128 id) = NtFile.Identity(file);
            (bool directory, long length) = NtFile.Standard(file);
            (long lastWrite, long change) = NtFile.Times(file);
            return directory ? null : string.Create(CultureInfo.InvariantCulture, $"{volume:x16}:{id:x32}:{length}:{lastWrite}:{change}");
        }
        catch (WorkspacePathException absent) when (absent.Code == ErrorCodes.PathNotFound || absent.Code == ErrorCodes.PathWrongKind)
        {
            return null;
        }
    }

    /// <summary>
    /// Opens a directory of the workspace for a walk (plan revision 59, M3); <paramref name="path"/> null opens the root.
    /// The directory is resolved and judged like every other path, and what is inside it is then opened relative to it.
    /// </summary>
    public WorkspaceDirectory OpenWalk(string? path = null)
    {
        ulong volume = NtFile.Identity(_root).VolumeSerial;
        if (path is null)
        {
            return new WorkspaceDirectory(_resolver, _resolver.ReopenRoot(), null, volume);
        }

        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        SafeFileHandle directory = _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, ComponentResolver.DirectoryAccess, ComponentResolver.ShareAll, directory: true);
        return new WorkspaceDirectory(_resolver, directory, string.Join('/', parsed.Components), volume);
    }

    /// <summary>Lists a directory; <paramref name="path"/> null lists the root. At most <see cref="MaxListEntries"/> entries.</summary>
    public IReadOnlyList<WorkspaceEntry> List(string? path)
    {
        using SafeFileHandle directory = OpenListed(path);
        return DirectoryListing.Read(directory, MaxListEntries, path ?? RootPath);
    }

    /// <summary>
    /// Lists a directory as <see cref="List(string?)"/> does, except that of one with more than <see cref="MaxListEntries"/>
    /// entries it returns the first ones the file system gives and sets <paramref name="truncated"/> (audit T15).
    /// </summary>
    public IReadOnlyList<WorkspaceEntry> List(string? path, out bool truncated)
    {
        using SafeFileHandle directory = OpenListed(path);
        return DirectoryListing.ReadUpTo(directory, MaxListEntries, out truncated);
    }

    /// <summary>Creates a directory and any missing parents. Existing directories are left alone.</summary>
    public void CreateDirectory(string path)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle created = _resolver.Walk(parsed, parsed.Components.Count, create: true);
    }

    /// <summary>
    /// Replaces a file's content atomically, if and only if its current content is what the caller last saw
    /// (PA-7). The new content is written to a sibling temporary file, flushed, and renamed over the target; the
    /// file that was written is then read back through the handle that wrote it, before the write lock is
    /// released.
    /// </summary>
    /// <param name="path">The target file. Its directory must exist.</param>
    /// <param name="content">The new content, at most <see cref="MaxWriteBytes"/>.</param>
    /// <param name="expected">The digest of the content the caller last saw, or null when the file must not exist yet.</param>
    /// <returns>The digest of the content now stored.</returns>
    /// <exception cref="WorkspacePathException">
    /// <see cref="ErrorCodes.PathCasMismatch"/> when the target is not what was expected (nothing was changed and
    /// no temporary file remains); <see cref="ErrorCodes.DurabilityUnknown"/> when the read-back differs.
    /// </exception>
    public Sha256Digest WriteAtomic(string path, ReadOnlyMemory<byte> content, Sha256Digest? expected)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        if (content.Length > MaxWriteBytes)
        {
            throw new WorkspacePathException(ErrorCodes.PathLimitExceeded, $"A write is at most {MaxWriteBytes} bytes.");
        }

        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        using SafeFileHandle held = WriteLocks.Acquire(parent, parsed);
        return WriteAndRename(parent, parsed, content.Span, expected);
    }

    /// <summary>
    /// Removes a file if and only if its content is <paramref name="expected"/> (P4.4 contract 18; plan revision 50,
    /// U3): under the file's write lock, through a handle that lets nobody else write, rename or delete the file while
    /// its content is compared, and that is then marked for deletion. A link is never followed.
    /// </summary>
    /// <exception cref="WorkspacePathException">
    /// <see cref="ErrorCodes.PathCasMismatch"/> when no file has that name or it is not what was expected; nothing was removed.
    /// </exception>
    public void RemoveExpected(string path, Sha256Digest expected)
    {
        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        using SafeFileHandle held = WriteLocks.Acquire(parent, parsed);
        using SafeFileHandle? target = OpenFileIfPresent(parent, parsed, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ | FILE_ACCESS_RIGHTS.DELETE, FILE_SHARE_MODE.FILE_SHARE_READ);
        if (target is null || Sha256Digest.Compute(ReadAll(target, parsed)) != expected)
        {
            throw Mismatch(parsed);
        }

        if (!NtFile.DeleteOnClose(target))
        {
            throw NtFile.IoFailure("SetFileInformationByHandle");
        }
    }

    /// <inheritdoc />
    public void Dispose() => _root.Dispose();

    private static WorkspacePathException Mismatch(WorkspacePath path) =>
        new(ErrorCodes.PathCasMismatch, $"'{path}' is not in the state the write expected; nothing was changed.");

    private static byte[] ReadAll(SafeFileHandle file, WorkspacePath path)
    {
        long length = RandomAccess.GetLength(file);
        if (length > MaxReadBytes)
        {
            throw new WorkspacePathException(ErrorCodes.PathLimitExceeded, $"'{path}' is {length} bytes; one read returns at most {MaxReadBytes}.");
        }

        byte[] content = new byte[length];
        int total = 0;
        while (total < content.Length)
        {
            int read = RandomAccess.Read(file, content.AsSpan(total), total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total == content.Length ? content : content[..total];
    }

    /// <summary>
    /// Writes the temporary file, compares the target with what the caller expected, renames the temporary
    /// over it, and reads it back. On any failure before the rename the temporary file is deleted and the
    /// target is untouched. The caller holds the write lock throughout.
    /// </summary>
    /// <returns>The digest of the content, once the file that was written has been read back and holds it.</returns>
    private Sha256Digest WriteAndRename(SafeFileHandle parent, WorkspacePath path, ReadOnlySpan<byte> content, Sha256Digest? expected)
    {
        using SafeFileHandle temporary = CreateTemporary(parent, path);
        bool renamed = false;
        try
        {
            RandomAccess.Write(temporary, content, fileOffset: 0);
            NtFile.Flush(temporary);
            RequireExpected(parent, path, expected);
            NTSTATUS status = NtFile.RenameInPlace(temporary, path.Components[^1], replace: expected is not null);
            if (status.Value < 0)
            {
                throw status.Value == NtFile.NameCollision
                    ? Mismatch(path)
                    : new WorkspacePathException(ErrorCodes.PathIoFailed, string.Create(CultureInfo.InvariantCulture, $"'{path}' could not be replaced (status 0x{status.Value:X8})."));
            }

            renamed = true;
        }
        finally
        {
            if (!renamed)
            {
                NtFile.DeleteOnClose(temporary);
            }
        }

        // PA-7: read back and compare. The handle that wrote the bytes is the target now, and the write lock is
        // still held: what is read is the file this call wrote, whatever has happened to the name since.
        Sha256Digest written = Sha256Digest.Compute(content);
        return Sha256Digest.Compute(ReadAll(temporary, path)) == written
            ? written
            : throw new WorkspacePathException(ErrorCodes.DurabilityUnknown, $"'{path}' does not hold the content that was just written.");
    }

    private SafeFileHandle CreateTemporary(SafeFileHandle parent, WorkspacePath path)
    {
        Span<byte> random = stackalloc byte[8];
        while (true)
        {
            _random.Fill(random);
            NTSTATUS status = NtFile.OpenChild(
                parent,
                ".ag1s-" + Convert.ToHexStringLower(random) + ".tmp",
                // Read access is for the read-back: the file is verified through the handle that wrote it.
                FILE_ACCESS_RIGHTS.FILE_GENERIC_READ | FILE_ACCESS_RIGHTS.FILE_GENERIC_WRITE | FILE_ACCESS_RIGHTS.DELETE,
                FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_DELETE,
                NTCREATEFILE_CREATE_DISPOSITION.FILE_CREATE,
                NTCREATEFILE_CREATE_OPTIONS.FILE_NON_DIRECTORY_FILE,
                out SafeFileHandle temporary);
            if (status.Value >= 0)
            {
                return temporary;
            }

            temporary.Dispose();
            if (status.Value != NtFile.NameCollision)
            {
                throw NtFile.OpenFailure(status, path);
            }
        }
    }

    /// <summary>The compare of compare-and-swap, made while the write lock is held.</summary>
    private void RequireExpected(SafeFileHandle parent, WorkspacePath path, Sha256Digest? expected)
    {
        using SafeFileHandle? target = OpenFileIfPresent(parent, path, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ, ComponentResolver.ShareAll);
        bool asExpected = target is null
            ? expected is null
            : expected is { } digest && Sha256Digest.Compute(ReadAll(target, path)) == digest;
        if (!asExpected)
        {
            throw Mismatch(path);
        }
    }

    /// <summary>Opens the last component as a file, or returns null when nothing has that name. The caller holds its write lock.</summary>
    private SafeFileHandle? OpenFileIfPresent(SafeFileHandle parent, WorkspacePath path, FILE_ACCESS_RIGHTS access, FILE_SHARE_MODE share)
    {
        try
        {
            return _resolver.OpenComponent(parent, path, path.Components.Count - 1, access, share, directory: false, holdsWriteLock: true);
        }
        catch (WorkspacePathException absent) when (absent.Code == ErrorCodes.PathNotFound)
        {
            return null;
        }
    }

    /// <summary>A handle of the directory to list; null opens the root again.</summary>
    private SafeFileHandle OpenListed(string? path)
    {
        if (path is null)
        {
            // An enumeration position belongs to a handle, so the shared root handle is never enumerated itself.
            return _resolver.ReopenRoot();
        }

        WorkspacePath parsed = WorkspacePath.Parse(path);
        using SafeFileHandle parent = _resolver.OpenParent(parsed, create: false);
        return _resolver.OpenComponent(parent, parsed, parsed.Components.Count - 1, ComponentResolver.DirectoryAccess, ComponentResolver.ShareAll, directory: true);
    }
}
