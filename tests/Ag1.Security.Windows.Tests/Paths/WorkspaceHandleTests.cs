using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>Reading, listing and creating through a workspace handle (design spec §7.7 PA-1, PA-3, PA-8).</summary>
public sealed class WorkspaceHandleTests : IDisposable
{
    private readonly TestWorkspace _workspace = new();

    [Fact]
    public void A_file_is_read_through_either_separator_and_any_letter_case()
    {
        _workspace.Write(Path.Combine("src", "App", "Program.cs"), "class Program;");
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal("class Program;", Text(workspace.ReadAllBytes("src/App/Program.cs")));
        Assert.Equal("class Program;", Text(workspace.ReadAllBytes(@"src\App\Program.cs")));
        Assert.Equal("class Program;", Text(workspace.ReadAllBytes("SRC/app/PROGRAM.CS")));
        Assert.Equal(Sha256Digest.Compute("class Program;"u8), workspace.DigestOf("src/App/Program.cs"));
        Assert.Equal(_workspace.Root, workspace.RootPath, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void What_does_not_exist_is_not_found_and_has_no_digest()
    {
        _workspace.Write("present.txt", "x");
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(ErrorCodes.PathNotFound, Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("absent.txt")).Code);
        Assert.Equal(ErrorCodes.PathNotFound, Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("absent/file.txt")).Code);
        Assert.Equal(ErrorCodes.PathNotFound, Assert.Throws<WorkspacePathException>(() => workspace.List("absent")).Code);
        Assert.Null(workspace.DigestOf("absent.txt"));
    }

    [Fact]
    public void A_directory_is_not_a_file_and_a_file_is_not_a_directory()
    {
        _workspace.Write(Path.Combine("dir", "file.txt"), "x");
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(ErrorCodes.PathWrongKind, Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("dir")).Code);
        Assert.Equal(ErrorCodes.PathWrongKind, Assert.Throws<WorkspacePathException>(() => workspace.List("dir/file.txt")).Code);
        Assert.Equal(ErrorCodes.PathWrongKind, Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("dir/file.txt/deeper")).Code);
        Assert.Equal(ErrorCodes.PathWrongKind, Assert.Throws<WorkspacePathException>(() => workspace.CreateDirectory("dir/file.txt")).Code);
        Assert.Equal(ErrorCodes.PathWrongKind, Assert.Throws<WorkspacePathException>(() => workspace.DigestOf("dir")).Code);
    }

    [Fact]
    public void A_listing_is_in_ordinal_order_and_says_what_each_entry_is()
    {
        _workspace.Write("b.txt", "12345");
        _workspace.Write("A.txt", string.Empty);
        _workspace.Write(Path.Combine("sub", "inner.txt"), "xy");
        _workspace.Junction("link", _workspace.Outside);
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(
            [
                new WorkspaceEntry("A.txt", IsDirectory: false, IsReparsePoint: false, 0),
                new WorkspaceEntry("b.txt", IsDirectory: false, IsReparsePoint: false, 5),
                new WorkspaceEntry("link", IsDirectory: true, IsReparsePoint: true, 0),
                new WorkspaceEntry("sub", IsDirectory: true, IsReparsePoint: false, 0),
            ],
            workspace.List(null).Select(static entry => entry with { LastWriteTime = 0 }));
        Assert.Equal([new WorkspaceEntry("inner.txt", IsDirectory: false, IsReparsePoint: false, 2)], workspace.List("sub").Select(static entry => entry with { LastWriteTime = 0 }));

        // Every entry carries the time it was last written, which is some moment within the last day.
        long now = TimeProvider.System.GetUtcNow().ToFileTime();
        Assert.All(workspace.List(null), entry => Assert.InRange(entry.LastWriteTime, now - TimeSpan.FromDays(1).Ticks, now + TimeSpan.FromMinutes(1).Ticks));
        Assert.Equal(workspace.List(null), workspace.List(null));
    }

    [Fact]
    public void Directories_are_created_with_their_missing_parents_and_existing_ones_are_left_alone()
    {
        _workspace.Write(Path.Combine("a", "keep.txt"), "keep");
        using WorkspaceHandle workspace = _workspace.Open();

        workspace.CreateDirectory("a/b/c");
        workspace.CreateDirectory("a/b/c");
        workspace.CreateDirectory("a");
        workspace.CreateDirectory("solo");

        Assert.True(Directory.Exists(Path.Combine(_workspace.Root, "a", "b", "c")));
        Assert.True(Directory.Exists(Path.Combine(_workspace.Root, "solo")));
        Assert.Equal("keep", Text(workspace.ReadAllBytes("a/keep.txt")));
        Assert.Empty(workspace.List("a/b/c"));
    }

    [Fact]
    public void One_read_returns_at_most_eight_mebibytes()
    {
        File.WriteAllBytes(Path.Combine(_workspace.Root, "limit.bin"), new byte[WorkspaceHandle.MaxReadBytes]);
        File.WriteAllBytes(Path.Combine(_workspace.Root, "over.bin"), new byte[WorkspaceHandle.MaxReadBytes + 1]);
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(WorkspaceHandle.MaxReadBytes, workspace.ReadAllBytes("limit.bin").Length);
        WorkspacePathException error = Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("over.bin"));
        Assert.Equal(ErrorCodes.PathLimitExceeded, error.Code);
        Assert.Equal(ErrorClass.Capacity, error.Class);
    }

    [Fact]
    public void One_listing_returns_at_most_ten_thousand_entries()
    {
        string full = Directory.CreateDirectory(Path.Combine(_workspace.Root, "full")).FullName;
        for (int index = 0; index < WorkspaceHandle.MaxListEntries; index++)
        {
            File.WriteAllBytes(Path.Combine(full, $"f{index:D5}"), []);
        }

        using WorkspaceHandle workspace = _workspace.Open();
        IReadOnlyList<WorkspaceEntry> atLimit = workspace.List("full");
        File.WriteAllBytes(Path.Combine(full, "one-more"), []);

        Assert.Equal(WorkspaceHandle.MaxListEntries, atLimit.Count);
        Assert.Equal("f00000", atLimit[0].Name);
        Assert.Equal("f09999", atLimit[^1].Name);
        Assert.Equal(ErrorCodes.PathLimitExceeded, Assert.Throws<WorkspacePathException>(() => workspace.List("full")).Code);
        Assert.Equal(32, WorkspaceHandle.MaxRecursionDepth);
    }

    [Fact]
    public void The_root_must_be_the_very_directory_that_was_granted()
    {
        _workspace.Write("inside.txt", "inside");
        Directory.Move(_workspace.Root, _workspace.Root + "-moved");
        Directory.CreateDirectory(_workspace.Root);
        File.WriteAllText(Path.Combine(_workspace.Root, "inside.txt"), "imposter");

        WorkspacePathException replaced = Assert.Throws<WorkspacePathException>(() => _workspace.Open());
        WorkspacePathException wrongVolume = Assert.Throws<WorkspacePathException>(
            () => WorkspaceHandle.Open(TestWorkspace.GrantFor(_workspace.Root) with { VolumeSerial = 1 }, new SeededRandomSource(1)));
        WorkspacePathException missing = Assert.Throws<WorkspacePathException>(
            () => WorkspaceHandle.Open(_workspace.Grant with { RootPath = _workspace.Root + "-gone" }, new SeededRandomSource(1)));

        Assert.Equal(ErrorCodes.WorkspaceIdentityMismatch, replaced.Code);
        Assert.Equal(ErrorClass.Containment, replaced.Class);
        Assert.Equal(ErrorCodes.WorkspaceIdentityMismatch, wrongVolume.Code);
        Assert.Equal(ErrorCodes.PathNotFound, missing.Code);
    }

    [Fact]
    public void An_open_workspace_follows_its_directory_not_the_path_it_once_had()
    {
        _workspace.Write("inside.txt", "inside");
        using WorkspaceHandle workspace = _workspace.Open();

        Directory.Move(_workspace.Root, _workspace.Root + "-renamed");
        Directory.CreateDirectory(_workspace.Root);
        File.WriteAllText(Path.Combine(_workspace.Root, "inside.txt"), "imposter");

        Assert.Equal("inside", Text(workspace.ReadAllBytes("inside.txt")));
        workspace.WriteAtomic("new.txt", "written"u8.ToArray(), expected: null);
        Assert.True(File.Exists(Path.Combine(_workspace.Root + "-renamed", "new.txt")));
        Assert.False(File.Exists(Path.Combine(_workspace.Root, "new.txt")));
    }

    public void Dispose() => _workspace.Dispose();

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
