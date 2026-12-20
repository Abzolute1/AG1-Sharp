using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// Design spec §7.7: what cannot be proven about a handle is an error, never a guess. A fact the system will
/// not give, an open the system refuses and a directory whose access control cannot be read each become the
/// product's own error, with the workspace untouched.
/// </summary>
public sealed class UnverifiableTests : IDisposable
{
    private readonly TestWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void A_volume_relative_name_must_confirm_the_granted_root_or_a_child_of_it()
    {
        WorkspaceGrant grant = _workspace.Grant;
        using SafeFileHandle root = NtFile.OpenDirectoryByPath(_workspace.Root);
        string folder = Directory.CreateDirectory(Path.Combine(_workspace.Root, "Files æ")).FullName;
        using SafeFileHandle child = NtFile.OpenDirectoryByPath(folder);
        using SafeFileHandle file = File.OpenHandle(_workspace.Write("normal.txt", "yes"));
        using SafeFileHandle outside = NtFile.OpenDirectoryByPath(_workspace.Outside);

        Assert.Equal(grant.RootPath, NtFile.PathOnGrantedVolume(root, grant));
        Assert.Equal(folder, NtFile.PathOnGrantedVolume(child, grant));
        Assert.Equal(Path.Combine(_workspace.Root, "normal.txt"), NtFile.PathOnGrantedVolume(file, grant));
        Reject(root, grant with { VolumeSerial = grant.VolumeSerial ^ 1 });
        Reject(root, grant with { FileId = grant.FileId ^ 1 });
        Reject(root, grant with { RootPath = grant.RootPath[..^1] });
        Reject(child, grant with { RootPath = grant.RootPath[..^1] });
        Reject(child, grant with { VolumeSerial = grant.VolumeSerial ^ 1 });
        Reject(child, grant with { RootPath = @"\\server\share\folder" });
        Reject(outside, grant);

        static void Reject(SafeFileHandle handle, WorkspaceGrant expected) =>
            Assert.Equal(ErrorCodes.PathIoFailed, Assert.Throws<WorkspacePathException>(() => NtFile.PathOnGrantedVolume(handle, expected)).Code);
    }

    [Fact]
    public void Facts_the_system_will_not_give_about_a_handle_are_io_failures()
    {
        // A pipe is a valid handle that has no name in a directory, no file id and no entries.
        using var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        using var handle = new SafeFileHandle(pipe.SafePipeHandle.DangerousGetHandle(), ownsHandle: false);

        WorkspacePathException name = Assert.Throws<WorkspacePathException>(() => NtFile.NormalizedLeafName(handle));
        WorkspacePathException identity = Assert.Throws<WorkspacePathException>(() => NtFile.Identity(handle));
        WorkspacePathException listing = Assert.Throws<WorkspacePathException>(() => DirectoryListing.Read(handle, 10, "pipe"));

        Assert.All((WorkspacePathException[])[name, identity, listing], static error =>
        {
            Assert.Equal(ErrorCodes.PathIoFailed, error.Code);
            Assert.Contains("failed with error", error.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void An_error_while_inspecting_an_opened_folder_releases_its_handle_immediately()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_workspace.Root, "held")).FullName;
        // Listing is permitted, but asking for the reparse tag on this handle is not. The query fails after the
        // directory was opened without delete sharing. The failed open must not pin the directory until finalization.
        WorkspacePathException error = Assert.Throws<WorkspacePathException>(() => AbsolutePath.Open(
            folder,
            FILE_ACCESS_RIGHTS.FILE_LIST_DIRECTORY,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
            directory: true,
            out _));
        Assert.Equal(ErrorCodes.PathIoFailed, error.Code);
        Directory.Delete(folder);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void A_handle_that_may_not_write_cannot_be_flushed()
    {
        string file = _workspace.Write("read-only.txt", "content");
        using SafeFileHandle readOnly = File.OpenHandle(file, FileMode.Open, FileAccess.Read);

        WorkspacePathException error = Assert.Throws<WorkspacePathException>(() => NtFile.Flush(readOnly));

        Assert.Equal(ErrorCodes.PathIoFailed, error.Code);
        Assert.StartsWith("FlushFileBuffers ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NtFile.NameNotFound, "AG1-PTH-005")]
    [InlineData(NtFile.PathNotFound, "AG1-PTH-005")]
    [InlineData(NtFile.NotADirectory, "AG1-PTH-005")]
    [InlineData(NtFile.AccessDenied, "AG1-PTH-006")]
    [InlineData(NtFile.SharingViolation, "AG1-PTH-011")]
    [InlineData(unchecked((int)0xC0000001), "AG1-PTH-011")]
    public void The_status_of_a_refused_open_decides_the_error(int status, string code)
    {
        WorkspacePathException error = NtFile.OpenFailure(new NTSTATUS(status), WorkspacePath.Parse("some/file.txt"));

        Assert.Equal(code, error.Code.ToString());
        Assert.Contains(@"some\file.txt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_write_into_a_directory_that_refuses_new_files_is_denied_and_leaves_nothing()
    {
        string locked = Path.GetDirectoryName(_workspace.Write(Path.Combine("locked", "existing.txt"), "kept"))!;
        var directory = new DirectoryInfo(locked);
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        DirectorySecurity security = directory.GetAccessControl();
        security.AddAccessRule(deny);
        directory.SetAccessControl(security);
        try
        {
            using WorkspaceHandle workspace = _workspace.Open();

            WorkspacePathException error = Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("locked/new.txt", "x"u8.ToArray(), expected: null));

            Assert.Equal(ErrorCodes.PathAccessDenied, error.Code);
            Assert.Equal(["existing.txt"], TestWorkspace.NamesIn(locked));
            Assert.Equal("kept", System.Text.Encoding.UTF8.GetString(workspace.ReadAllBytes("locked/existing.txt")));
        }
        finally
        {
            security.RemoveAccessRule(deny);
            directory.SetAccessControl(security);
        }
    }

    [Fact]
    public void A_directory_whose_access_control_cannot_be_read_is_a_grant_error()
    {
        string missing = Path.Combine(_workspace.Outside, "never-created");

        ContainmentException read = Assert.Throws<ContainmentException>(() => DirectoryAcl.ReadSddl(missing));
        ContainmentException grant = Assert.Throws<ContainmentException>(() => DirectoryAcl.Grant(missing, ("S-1-15-3-1", DirectoryAcl.ReadAndExecute)));

        Assert.Equal(ErrorCodes.GrantAclFailed, read.Code);
        Assert.Equal(ErrorCodes.GrantAclFailed, grant.Code);
        Assert.Contains(missing, read.Message, StringComparison.Ordinal);
    }
}
