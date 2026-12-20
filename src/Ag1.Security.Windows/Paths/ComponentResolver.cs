using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Wdk.Storage.FileSystem;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Paths;

/// <summary>
/// Resolves a workspace path one component at a time, each relative to the handle of the one before it, never
/// following a link (design spec §7.7, PA-3 … PA-6). Every component is opened first and judged afterwards,
/// from its handle: what is judged is therefore what was opened, whatever anyone does to the names meanwhile.
/// </summary>
internal sealed class ComponentResolver
{
    /// <summary>Full sharing: opening something here never makes another program's access fail.</summary>
    public const FILE_SHARE_MODE ShareAll = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE;

    /// <summary>The access a directory is opened with to list it or to open something inside it.</summary>
    public const FILE_ACCESS_RIGHTS DirectoryAccess = FILE_ACCESS_RIGHTS.FILE_LIST_DIRECTORY | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES;

    private const int OpenAttempts = 16;
    private const int AbsentLookups = 3;

    /// <summary>How long a reader waits for a replacement under way to finish before it reports the name absent.</summary>
    internal static readonly TimeSpan ReplacementWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// For tests only: called on the reading thread with the name, after a lookup found it absent and before its lock
    /// is looked at, so that a test can make a writer finish exactly in that window. Null in the product.
    /// </summary>
    [ThreadStatic]
    internal static Action<string>? BeforeLockCheck;
    private const NTCREATEFILE_CREATE_OPTIONS AnyKind = default;

    private readonly SafeFileHandle _root;

    private readonly WorkspaceGrant _grant;

    /// <summary>Creates a resolver for the verified workspace. The caller owns the open root.</summary>
    public ComponentResolver(SafeFileHandle root, WorkspaceGrant grant)
    {
        _root = root;
        _grant = grant;
    }

    public string FinalPath(SafeFileHandle handle) => NtFile.WorkspacePathOf(handle, _grant);

    /// <summary>Opens the root again through itself, giving a handle the caller owns.</summary>
    public SafeFileHandle ReopenRoot()
    {
        NTSTATUS status = NtFile.OpenChild(_root, string.Empty, DirectoryAccess, ShareAll, NTCREATEFILE_CREATE_DISPOSITION.FILE_OPEN, NTCREATEFILE_CREATE_OPTIONS.FILE_DIRECTORY_FILE, out SafeFileHandle copy);
        if (status.Value < 0)
        {
            copy.Dispose();
            throw new WorkspacePathException(ErrorCodes.PathIoFailed, $"The workspace root could not be reopened (status 0x{status.Value:X8}).");
        }

        return copy;
    }

    /// <summary>The directory that holds the last component: the root itself, or the result of walking the others.</summary>
    public SafeFileHandle OpenParent(WorkspacePath path, bool create) =>
        path.Components.Count == 1 ? ReopenRoot() : Walk(path, path.Components.Count - 1, create);

    /// <summary>Opens the first <paramref name="count"/> components as directories, checking each (PA-3 … PA-6).</summary>
    public SafeFileHandle Walk(WorkspacePath path, int count, bool create)
    {
        SafeFileHandle current = _root;
        for (int index = 0; index < count; index++)
        {
            SafeFileHandle next;
            try
            {
                next = create
                    ? OpenOrCreateDirectory(current, path, index)
                    : OpenComponent(current, path, index, DirectoryAccess, ShareAll, directory: true);
            }
            finally
            {
                if (!ReferenceEquals(current, _root))
                {
                    current.Dispose();
                }
            }

            current = next;
        }

        return current;
    }

    /// <summary>
    /// Opens one existing component, whatever it is, and only then judges it: not a link (PA-4), opened under its
    /// own name (PA-5), under the root (PA-6), and of the kind the caller needs.
    /// </summary>
    /// <param name="parent">The directory that holds the component.</param>
    /// <param name="path">The path.</param>
    /// <param name="index">The component's position in the path.</param>
    /// <param name="access">The access it is opened with.</param>
    /// <param name="share">What it lets others do meanwhile.</param>
    /// <param name="directory">Whether it must be a directory.</param>
    /// <param name="holdsWriteLock">
    /// True when the caller holds the write lock of this very component (a writer comparing its target): it must not
    /// wait for a replacement under way, since the only one there can be is its own.
    /// </param>
    public SafeFileHandle OpenComponent(SafeFileHandle parent, WorkspacePath path, int index, FILE_ACCESS_RIGHTS access, FILE_SHARE_MODE share, bool directory, bool holdsWriteLock = false)
    {
        for (int attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (OpenAndJudge(parent, path, index, access, share, holdsWriteLock) is not { } handle)
            {
                // What was opened was replaced or deleted before it could be judged. The name now leads
                // elsewhere, so it is opened and judged again from the start.
                continue;
            }

            if (NtFile.Standard(handle).IsDirectory == directory)
            {
                return handle;
            }

            handle.Dispose();
            throw new WorkspacePathException(
                ErrorCodes.PathWrongKind,
                directory ? $"'{path.Components[index]}' in '{path}' is not a directory." : $"'{path}' is a directory, not a file.");
        }

        throw new WorkspacePathException(ErrorCodes.PathIoFailed, $"'{path}' kept being replaced while it was being opened.");
    }

    private SafeFileHandle OpenOrCreateDirectory(SafeFileHandle parent, WorkspacePath path, int index)
    {
        while (true)
        {
            NTSTATUS status = NtFile.OpenChild(parent, path.Components[index], DirectoryAccess, ShareAll, NTCREATEFILE_CREATE_DISPOSITION.FILE_CREATE, NTCREATEFILE_CREATE_OPTIONS.FILE_DIRECTORY_FILE, out SafeFileHandle created);
            if (status.Value >= 0)
            {
                // A directory this call created is new: it is neither a link nor another name for something else.
                return created;
            }

            created.Dispose();
            if (status.Value != NtFile.NameCollision)
            {
                throw NtFile.OpenFailure(status, path);
            }

            try
            {
                return OpenComponent(parent, path, index, DirectoryAccess, ShareAll, directory: true);
            }
            catch (WorkspacePathException gone) when (gone.Code == ErrorCodes.PathNotFound)
            {
                // It existed a moment ago and was removed before it could be opened: try to create it again.
            }
        }
    }

    /// <summary>
    /// Opens one component and returns its handle only if it passed every check. A handle that fails is closed
    /// and the path refused, with one exception: when the object was unlinked after it was opened (a file
    /// atomically replaced, for instance) its name can no longer be checked, and null tells the caller to open
    /// the name again.
    /// </summary>
    private SafeFileHandle? OpenAndJudge(SafeFileHandle parent, WorkspacePath path, int index, FILE_ACCESS_RIGHTS access, FILE_SHARE_MODE share, bool holdsWriteLock)
    {
        NTSTATUS status = OpenExisting(parent, path.Components[index], access, share, holdsWriteLock, out SafeFileHandle opened);
        SafeFileHandle? owned = opened;
        try
        {
            if (status.Value < 0)
            {
                throw NtFile.OpenFailure(status, path);
            }

            PathRefusal refusal = JudgeOrRefuse(opened, path.Components[index]);
            if (refusal == PathRefusal.None)
            {
                owned = null;
                return opened;
            }

            return refusal != PathRefusal.ReparsePoint && NtFile.IsUnlinked(opened)
                ? null
                : throw new WorkspacePathException(refusal, Describe(refusal, path, index));
        }
        finally
        {
            owned?.Dispose();
        }
    }

    /// <summary>
    /// Opens an existing name. While a file is being replaced by a rename, its name can be absent for an
    /// instant: the old file is already unlinked and the new one not yet linked. A name that is not found is
    /// looked up again twice; when it is still absent and one of AG1's writers holds the target's write lock
    /// (<see cref="WriteLocks"/>), a replacement is under way, and the name is looked up again until the lock is
    /// gone, which it is only once the rename is done. A file that really does not exist costs two more lookups
    /// and one look at its lock and one more lookup; only a name that some other program removes and recreates can
    /// still be seen absent.
    /// </summary>
    /// <remarks>
    /// This wait cannot deadlock. Only <see cref="WorkspaceHandle.WriteAtomic"/> takes a write lock, one at a time
    /// and for one file; it takes it holding no other, and under it the only name it looks up is its own target,
    /// with <paramref name="holdsWriteLock"/> set, which never waits. So no one who waits here holds a lock another
    /// waiter needs, and the wait is bounded by <see cref="ReplacementWait"/> as well.
    /// </remarks>
    private static NTSTATUS OpenExisting(SafeFileHandle parent, string name, FILE_ACCESS_RIGHTS access, FILE_SHARE_MODE share, bool holdsWriteLock, out SafeFileHandle opened)
    {
        var pause = default(SpinWait);
        long started = TimeProvider.System.GetTimestamp();
        for (int attempt = 1; ; attempt++)
        {
            NTSTATUS status = NtFile.OpenChild(parent, name, access, share, NTCREATEFILE_CREATE_DISPOSITION.FILE_OPEN, AnyKind, out opened);
            if (status.Value != NtFile.NameNotFound)
            {
                return status;
            }

            if (attempt >= AbsentLookups && holdsWriteLock)
            {
                return status;
            }

            if (attempt >= AbsentLookups)
            {
                BeforeLockCheck?.Invoke(name);
            }

            if (attempt >= AbsentLookups && !(WriteLocks.IsHeld(parent, name) && TimeProvider.System.GetElapsedTime(started) <= ReplacementWait))
            {
                // No replacement is under way, or the wait ran out. A writer may have renamed and let its lock go
                // between the lookup above and that look at the lock: the name is looked up once more, and that answer stands.
                opened.Dispose();
                return NtFile.OpenChild(parent, name, access, share, NTCREATEFILE_CREATE_DISPOSITION.FILE_OPEN, AnyKind, out opened);
            }

            opened.Dispose();
            pause.SpinOnce();
        }
    }

    private PathRefusal JudgeOrRefuse(SafeFileHandle opened, string component)
    {
        try
        {
            return Judge(opened, component);
        }
        catch (WorkspacePathException unverifiable) when (unverifiable.Code == ErrorCodes.PathIoFailed)
        {
            // A fact about the handle could not be read, for example because its directory was being renamed at
            // that moment. What cannot be proven to be inside the workspace is refused.
            return PathRefusal.OutsideRoot;
        }
    }

    /// <summary>Not a reparse point (PA-4), opened under its own name (PA-5), and under the root (PA-6).</summary>
    private PathRefusal Judge(SafeFileHandle opened, string component)
    {
        if (NtFile.IsReparsePoint(opened))
        {
            return PathRefusal.ReparsePoint;
        }

        if (!string.Equals(NtFile.NormalizedLeafName(opened), component, StringComparison.OrdinalIgnoreCase))
        {
            return PathRefusal.Alias;
        }

        // The root is asked where it is now: a workspace folder the user renamed is still the same workspace.
        return FinalPath(opened).StartsWith(FinalPath(_root) + @"\", StringComparison.OrdinalIgnoreCase)
            ? PathRefusal.None
            : PathRefusal.OutsideRoot;
    }

    private static string Describe(PathRefusal refusal, WorkspacePath path, int index) => refusal switch
    {
        PathRefusal.ReparsePoint => $"'{path.Components[index]}' in '{path}' is a link; links are never followed.",
        PathRefusal.Alias => $"'{path.Components[index]}' in '{path}' is another name for a file; use its own name.",
        _ => $"'{path}' could not be proven to be inside the workspace.",
    };
}
