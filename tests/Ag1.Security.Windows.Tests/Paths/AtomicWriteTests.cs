using System.Globalization;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// Design spec AC-2.10: the atomic write primitive of PA-7. A write happens only when the target is what the
/// caller last saw; a refused write changes nothing and leaves no file behind; concurrent writers never tear
/// the file and never lose an update.
/// </summary>
public sealed class AtomicWriteTests : IDisposable
{
    private const int Repetitions = 4_096;

    private static readonly byte[] First = Encoding.UTF8.GetBytes("first");
    private static readonly byte[] Second = Encoding.UTF8.GetBytes("second, longer than the first");

    private readonly TestWorkspace _workspace = new();

    [Fact]
    public void A_new_file_is_created_only_when_none_exists()
    {
        using WorkspaceHandle workspace = _workspace.Open();

        Sha256Digest written = workspace.WriteAtomic("new.txt", First, expected: null);
        WorkspacePathException again = Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("new.txt", Second, expected: null));

        Assert.Equal(Sha256Digest.Compute(First), written);
        Assert.Equal(ErrorCodes.PathCasMismatch, again.Code);
        Assert.Equal(ErrorClass.Conflict, again.Class);
        Assert.Equal(First, workspace.ReadAllBytes("new.txt"));
        Assert.Equal(["new.txt"], TestWorkspace.NamesIn(_workspace.Root));
    }

    [Fact]
    public void A_file_is_replaced_only_when_it_is_what_the_caller_last_saw()
    {
        using WorkspaceHandle workspace = _workspace.Open();
        Sha256Digest first = workspace.WriteAtomic("file.txt", First, expected: null);

        Sha256Digest second = workspace.WriteAtomic("file.txt", Second, first);
        WorkspacePathException stale = Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("file.txt", First, first));
        WorkspacePathException absent = Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("other.txt", First, first));

        Assert.Equal(Sha256Digest.Compute(Second), second);
        Assert.Equal(ErrorCodes.PathCasMismatch, stale.Code);
        Assert.Equal(ErrorCodes.PathCasMismatch, absent.Code);
        Assert.Equal(Second, workspace.ReadAllBytes("file.txt"));
        Assert.Equal(["file.txt"], TestWorkspace.NamesIn(_workspace.Root));
    }

    [Fact]
    public void A_write_needs_an_existing_directory_and_a_target_that_is_a_file()
    {
        _workspace.Write(Path.Combine("dir", "keep.txt"), "keep");
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(ErrorCodes.PathNotFound, Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("missing/file.txt", First, expected: null)).Code);
        Assert.Equal(ErrorCodes.PathWrongKind, Assert.Throws<WorkspacePathException>(() => workspace.WriteAtomic("dir", First, expected: null)).Code);
        workspace.CreateDirectory("missing");
        workspace.WriteAtomic("missing/file.txt", First, expected: null);

        Assert.Equal(First, workspace.ReadAllBytes("missing/file.txt"));
        Assert.Equal(["keep.txt"], TestWorkspace.NamesIn(Path.Combine(_workspace.Root, "dir")));
        Assert.Equal(["file.txt"], TestWorkspace.NamesIn(Path.Combine(_workspace.Root, "missing")));
    }

    [Fact]
    public void Content_over_eight_mebibytes_is_refused_before_anything_is_written()
    {
        using WorkspaceHandle workspace = _workspace.Open();

        WorkspacePathException error = Assert.Throws<WorkspacePathException>(
            () => workspace.WriteAtomic("big.bin", new byte[WorkspaceHandle.MaxWriteBytes + 1], expected: null));
        workspace.WriteAtomic("limit.bin", new byte[WorkspaceHandle.MaxWriteBytes], expected: null);

        Assert.Equal(ErrorCodes.PathLimitExceeded, error.Code);
        Assert.Equal(["limit.bin"], TestWorkspace.NamesIn(_workspace.Root));
    }

    [Fact]
    public async Task Concurrent_writers_never_tear_the_file_and_never_lose_an_update()
    {
        const int Writers = 8;
        const int IncrementsEach = 40;
        using WorkspaceHandle workspace = _workspace.Open();
        workspace.WriteAtomic("counter", Block(0), expected: null);
        using var stop = new CancellationTokenSource();

        Task<int> reader = Task.Run(() => ReadUntilStopped(workspace, stop.Token), TestContext.Current.CancellationToken);
        Task<int>[] writers = [.. Enumerable.Range(0, Writers).Select(_ => Task.Run(() => Increment(workspace, IncrementsEach), TestContext.Current.CancellationToken))];
        int[] conflicts = await Task.WhenAll(writers);
        await stop.CancelAsync();
        int reads = await reader;

        Assert.Equal(Writers * IncrementsEach, Value(workspace.ReadAllBytes("counter")));
        Assert.True(reads > 0);
        Assert.True(conflicts.Sum() >= 0);
        Assert.Equal(["counter"], TestWorkspace.NamesIn(_workspace.Root));
    }

    /// <summary>
    /// PA-7's read-back is made on the file the call wrote, while the write lock is still held (register row
    /// S-P2-40). Another program does not take that lock: here one deletes the target as fast as it can. A
    /// read-back that opened the target again by its name would find nothing, or somebody else's file.
    /// </summary>
    [Fact]
    public async Task The_read_back_is_of_the_file_that_was_written_even_when_another_program_removes_it_at_once()
    {
        const int Attempts = 600;
        using WorkspaceHandle workspace = _workspace.Open();
        string target = Path.Combine(_workspace.Root, "contested.txt");
        using var stop = new CancellationTokenSource();
        Task<int> remover = Task.Run(() => RemoveUntilStopped(target, stop.Token), TestContext.Current.CancellationToken);

        int written = 0;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                Assert.Equal(Sha256Digest.Compute(Second), workspace.WriteAtomic("contested.txt", Second, expected: null));
                written++;
            }
            catch (WorkspacePathException stillThere) when (stillThere.Code == ErrorCodes.PathCasMismatch)
            {
                // The file of the attempt before has not been removed yet; that is the compare of compare-and-swap, not the read-back.
            }
        }

        await stop.CancelAsync();
        int removed = await remover;

        Assert.True(written > Attempts / 4, $"only {written} of {Attempts} writes found the target absent");
        Assert.True(removed > 0);
    }

    public void Dispose() => _workspace.Dispose();

    /// <summary>Deletes the file whenever it exists; returns how often it did.</summary>
    private static int RemoveUntilStopped(string path, CancellationToken stop)
    {
        int removed = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    removed++;
                }
            }
            catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
            {
                // The writer holds it this instant; the next round removes it.
            }
        }

        return removed;
    }

    /// <summary>Adds one to the counter <paramref name="times"/> times, each by compare-and-swap; returns how often a swap lost.</summary>
    private static int Increment(WorkspaceHandle workspace, int times)
    {
        int conflicts = 0;
        for (int done = 0; done < times;)
        {
            byte[] seen = workspace.ReadAllBytes("counter");
            try
            {
                workspace.WriteAtomic("counter", Block(Value(seen) + 1), Sha256Digest.Compute(seen));
                done++;
            }
            catch (WorkspacePathException lost) when (lost.Code == ErrorCodes.PathCasMismatch)
            {
                conflicts++;
            }
        }

        return conflicts;
    }

    private static int ReadUntilStopped(WorkspaceHandle workspace, CancellationToken stop)
    {
        int reads = 0;
        while (!stop.IsCancellationRequested)
        {
            Value(workspace.ReadAllBytes("counter"));
            reads++;
        }

        return reads;
    }

    /// <summary>The number as eight digits, repeated: a torn file would hold two different numbers.</summary>
    private static byte[] Block(int value) =>
        Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(value.ToString("D8", CultureInfo.InvariantCulture), Repetitions)));

    private static int Value(byte[] block)
    {
        Assert.Equal(Repetitions * 8, block.Length);
        string first = Encoding.ASCII.GetString(block, 0, 8);
        for (int offset = 8; offset < block.Length; offset += 8)
        {
            Assert.True(block.AsSpan(offset, 8).SequenceEqual(block.AsSpan(0, 8)), "the file holds two different values: it was torn");
        }

        return int.Parse(first, CultureInfo.InvariantCulture);
    }
}
