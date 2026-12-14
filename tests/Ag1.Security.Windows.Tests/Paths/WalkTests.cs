using System.Text;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// A walk over held directories (design spec §7.7 PA-3 to PA-6; plan revision 59,
/// design notes M3), and the identities a file is known by. A directory opened for a walk is
/// resolved and judged as every path is; what is inside it is listed with each entry's 128-bit file id, the one the
/// entry's own handle gives, and opened relative to it, judged in turn. A link is listed and never opened; a file is not
/// opened as a directory, nor a directory as a file; and the volume is the root's.
/// </summary>
public sealed class WalkTests : IDisposable
{
    private readonly TestWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void A_walk_lists_each_entry_with_the_file_id_its_own_handle_gives_and_opens_what_is_inside_relative_to_it()
    {
        _workspace.Write("a.txt", "alpha");
        _workspace.Write("src/b.cs", "beta");
        _workspace.Write("src/deep/c.cs", "gamma");
        using WorkspaceHandle workspace = _workspace.Open();
        (ulong volume, _) = workspace.IdentityOf("a.txt");

        using WorkspaceDirectory root = workspace.OpenWalk();
        IReadOnlyList<WorkspaceEntry> entries = root.List();
        using WorkspaceDirectory src = root.OpenDirectory("src");
        using WorkspaceDirectory deep = src.OpenDirectory("deep");
        using WorkspaceDirectory reopened = workspace.OpenWalk("src/deep");

        Assert.Equal((null, "src", "src/deep", "src/deep"), (root.Path, src.Path, deep.Path, reopened.Path));
        Assert.Equal(["a.txt", "src"], entries.Select(static entry => entry.Name), StringComparer.Ordinal);
        Assert.Equal(workspace.IdentityOf("a.txt").FileId, entries[0].FileId);
        Assert.Equal((false, 5L), (entries[0].IsDirectory, entries[0].Length));
        Assert.True(entries[1].IsDirectory);
        Assert.Equal(workspace.IdentityOf("src/deep/c.cs").FileId, Assert.Single(deep.List()).FileId);
        Assert.Equal((volume, volume, volume), (root.VolumeSerial, deep.VolumeSerial, reopened.VolumeSerial));
        using (FileStream read = deep.OpenRead("c.cs"))
        using (var text = new StreamReader(read, Encoding.UTF8))
        {
            Assert.Equal("gamma", text.ReadToEnd());
        }

        // The listing without ids, as List gives it, has the same entries and no ids.
        Assert.All(workspace.List(null), static entry => Assert.Equal(UInt128.Zero, entry.FileId));
    }

    [Fact]
    public void A_link_is_listed_and_never_opened_and_a_file_and_a_directory_are_each_opened_only_as_what_they_are()
    {
        _workspace.Write("file.txt", "x");
        Directory.CreateDirectory(Path.Combine(_workspace.Root, "dir"));
        _workspace.Junction("link", _workspace.Outside);
        using WorkspaceHandle workspace = _workspace.Open();
        using WorkspaceDirectory root = workspace.OpenWalk();

        WorkspaceEntry link = Assert.Single(root.List(), static entry => string.Equals(entry.Name, "link", StringComparison.Ordinal));
        WorkspacePathException intoLink = Assert.Throws<WorkspacePathException>(() => root.OpenDirectory("link"));
        WorkspacePathException fileAsDirectory = Assert.Throws<WorkspacePathException>(() => root.OpenDirectory("file.txt"));
        WorkspacePathException directoryAsFile = Assert.Throws<WorkspacePathException>(() => root.OpenRead("dir"));
        WorkspacePathException absent = Assert.Throws<WorkspacePathException>(() => root.OpenRead("absent.txt"));
        WorkspacePathException named = Assert.Throws<WorkspacePathException>(() => root.OpenDirectory(".."));
        WorkspacePathException walkedLink = Assert.Throws<WorkspacePathException>(() => workspace.OpenWalk("link"));

        Assert.True(link.IsReparsePoint);
        Assert.Equal(ErrorCodes.PathRefusedReparsePoint, intoLink.Code);
        Assert.Equal((ErrorCodes.PathWrongKind, ErrorCodes.PathWrongKind), (fileAsDirectory.Code, directoryAsFile.Code));
        Assert.Equal(ErrorCodes.PathNotFound, absent.Code);
        Assert.NotEqual(ErrorCodes.PathNotFound, named.Code);
        Assert.Equal(ErrorCodes.PathRefusedReparsePoint, walkedLink.Code);
    }

    [Fact]
    public void A_file_is_known_by_its_volume_serial_file_id_size_and_times_and_a_directory_or_nothing_by_none()
    {
        _workspace.Write("notes/a.md", "one");
        using WorkspaceHandle workspace = _workspace.Open();

        (ulong volume, UInt128 id) = workspace.IdentityOf("notes/a.md");
        string? identity = workspace.FileIdentityOf("notes/a.md");
        string? directory = workspace.FileIdentityOf("notes");
        string? absent = workspace.FileIdentityOf("notes/none.md");

        string[] parts = identity!.Split(':');
        Assert.Equal(5, parts.Length);
        Assert.Equal((volume.ToString("x16", System.Globalization.CultureInfo.InvariantCulture), id.ToString("x32", System.Globalization.CultureInfo.InvariantCulture), "3"), (parts[0], parts[1], parts[2]));
        Assert.Equal(File.GetLastWriteTimeUtc(Path.Combine(_workspace.Root, "notes", "a.md")).ToFileTimeUtc().ToString(System.Globalization.CultureInfo.InvariantCulture), parts[3]);
        Assert.Null(directory);
        Assert.Null(absent);
        Assert.NotEqual(UInt128.Zero, id);
        Assert.Throws<WorkspacePathException>(() => workspace.IdentityOf("notes"));
    }
}
