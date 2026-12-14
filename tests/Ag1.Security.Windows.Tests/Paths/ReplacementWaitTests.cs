using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// The wait a reader makes for a replacement under way (PA-7, register row S-P2-40). A name that is missing while one
/// of AG1's writers holds the target's write lock is looked up again until the lock is gone; the writer itself, which
/// holds that lock, never waits for it; a file another program is deleting is reported absent, which a compare-and-swap
/// write turns into its own typed refusal.
/// </summary>
public sealed class ReplacementWaitTests : IDisposable
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("written while the reader waited");

    private readonly TestWorkspace _workspace = new();

    [Fact]
    public async Task A_reader_of_a_missing_name_waits_while_an_AG1_writer_holds_its_lock_and_then_finds_the_file()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        string target = Path.Combine(_workspace.Root, "late.txt");
        Task<byte[]> reader;
        using (FileStream held = HoldLock("late.txt"))
        {
            reader = Task.Run(() => workspace.ReadAllBytes("late.txt"), TestContext.Current.CancellationToken);

            // As AG1's writer does: the whole file is written apart and renamed into place, then the lock is let go.
            string apart = Path.Combine(_workspace.Root, "late.tmp");
            await File.WriteAllBytesAsync(apart, Content, TestContext.Current.CancellationToken);
            File.Move(apart, target);
        }

        Assert.Equal(Content, await reader);
    }

    [Fact]
    public async Task A_reader_waits_through_a_lock_that_is_being_released_and_finds_the_file()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        string target = Path.Combine(_workspace.Root, "released.txt");
        Task<byte[]> reader;
        using (var releasing = new FileStream(
            Path.Combine(_workspace.Root, WriteLocks.NameFor("released.txt")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose))
        {
            // The lock at the instant its holder lets it go: still there, already marked for deletion.
            Assert.True(MarkDeleted(releasing.SafeFileHandle));
            reader = Task.Run(() => workspace.ReadAllBytes("released.txt"), TestContext.Current.CancellationToken);
            string apart = Path.Combine(_workspace.Root, "released.tmp");
            await File.WriteAllBytesAsync(apart, Content, TestContext.Current.CancellationToken);
            File.Move(apart, target);
        }

        Assert.Equal(Content, await reader);
    }

    [Fact]
    public void A_writer_that_finishes_between_a_readers_lookup_and_its_look_at_the_lock_is_still_seen()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        string target = Path.Combine(_workspace.Root, "window.txt");
        string apart = Path.Combine(_workspace.Root, "window.tmp");
        File.WriteAllBytes(apart, Content);
        FileStream held = HoldLock("window.txt");
        bool finished = false;

        // The writer renames and lets its lock go after the reader's lookup missed the name and before the reader
        // looks at the lock: only the lookup the reader makes after finding no lock can see the file.
        ComponentResolver.BeforeLockCheck = name =>
        {
            if (!finished && string.Equals(name, "window.txt", StringComparison.Ordinal))
            {
                File.Move(apart, target);
                held.Dispose();
                finished = true;
            }
        };
        byte[] read;
        try
        {
            read = workspace.ReadAllBytes("window.txt");
        }
        finally
        {
            ComponentResolver.BeforeLockCheck = null;
            held.Dispose();
        }

        Assert.True(finished, "the reader never reached the window");
        Assert.Equal(Content, read);
    }

    [Fact]
    public void A_missing_name_is_reported_missing_only_once_the_wait_for_a_replacement_has_run_out()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        using FileStream held = HoldLock("never.txt");
        long started = TimeProvider.System.GetTimestamp();

        WorkspacePathException missing = Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("never.txt"));

        Assert.Equal(ErrorCodes.PathNotFound, missing.Code);
        Assert.True(TimeProvider.System.GetElapsedTime(started) >= ComponentResolver.ReplacementWait, "the reader did not wait for the writer");
    }

    [Fact]
    public void A_writer_never_waits_for_its_own_lock()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        long started = TimeProvider.System.GetTimestamp();

        for (int index = 0; index < 4; index++)
        {
            workspace.WriteAtomic($"new-{index}.txt", Content, expected: null);
        }

        Assert.True(TimeProvider.System.GetElapsedTime(started) < ComponentResolver.ReplacementWait, "a writer waited for the lock it held");
    }

    [Fact]
    public void A_file_another_program_is_deleting_is_reported_absent_and_refuses_every_write_with_the_typed_conflict()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        workspace.WriteAtomic("going.txt", Content, expected: null);
        string target = Path.Combine(_workspace.Root, "going.txt");

        using (var deleting = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose))
        {
            Assert.True(MarkDeleted(deleting.SafeFileHandle));

            WorkspacePathException read = Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("going.txt"));
            WorkspacePathException create = Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("going.txt", Content, expected: null));
            WorkspacePathException replace = Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("going.txt", Content, Sha256Digest.Compute(Content)));

            Assert.Equal(ErrorCodes.PathNotFound, read.Code);
            Assert.Equal(ErrorCodes.PathCasMismatch, create.Code);
            Assert.Equal(ErrorCodes.PathCasMismatch, replace.Code);
            Assert.Equal(ErrorClass.Conflict, create.Class);
        }

        workspace.WriteAtomic("going.txt", Content, expected: null);
        Assert.Equal(["going.txt"], TestWorkspace.NamesIn(_workspace.Root));
    }

    public void Dispose() => _workspace.Dispose();

    /// <summary>What one of AG1's writers holds while it replaces <paramref name="name"/>: its lock file, shared with no one.</summary>
    private FileStream HoldLock(string name) =>
        new(Path.Combine(_workspace.Root, WriteLocks.NameFor(name)), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    /// <summary>Marks the open file deleted the way a program that is not AG1 does: it is gone once its last handle closes.</summary>
    private static bool MarkDeleted(SafeFileHandle file) => NtFile.DeleteOnClose(file);
}
