using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// Design spec §7.7 PA-8: a file larger than one read is read in pieces, through a handle resolved like every
/// other; and a directory of the workspace can be named as a contained child's working directory.
/// </summary>
public sealed class StreamAndDirectoryTests : IDisposable
{
    private readonly TestWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void A_file_larger_than_one_read_returns_is_read_as_a_stream()
    {
        byte[] content = new byte[WorkspaceHandle.MaxReadBytes + 4_096];
        new SeededRandomSource(7).Fill(content);
        File.WriteAllBytes(Path.Combine(_workspace.Root, "big.bin"), content);
        using WorkspaceHandle workspace = _workspace.Open();

        WorkspacePathException tooLarge = Assert.Throws<WorkspacePathException>(() => workspace.ReadAllBytes("big.bin"));
        using FileStream stream = workspace.OpenRead("big.bin");
        byte[] hash = SHA256.HashData(stream);

        Assert.Equal(ErrorCodes.PathLimitExceeded, tooLarge.Code);
        Assert.Equal(SHA256.HashData(content), hash);
        Assert.Equal((content.Length, false), (stream.Length, stream.CanWrite));
    }

    [Fact]
    public void A_stream_goes_on_reading_the_file_it_opened_when_another_takes_its_name()
    {
        _workspace.Write("notes.txt", "the original content");
        using WorkspaceHandle workspace = _workspace.Open();

        using FileStream stream = workspace.OpenRead("notes.txt");
        File.Move(Path.Combine(_workspace.Root, "notes.txt"), Path.Combine(_workspace.Root, "moved.txt"));
        File.WriteAllText(Path.Combine(_workspace.Root, "notes.txt"), "an impostor");
        using var reader = new StreamReader(stream);

        Assert.Equal("the original content", reader.ReadToEnd());
    }

    [Fact]
    public void A_stream_is_opened_only_on_a_file_inside_the_workspace()
    {
        _workspace.Write(Path.Combine("sub", "inner.txt"), "inner");
        File.WriteAllText(Path.Combine(_workspace.Outside, "secret.txt"), "OUTSIDE");
        _workspace.Junction("link", _workspace.Outside);
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(ErrorCodes.PathNotFound, Assert.Throws<WorkspacePathException>(() => workspace.OpenRead("missing.txt")).Code);
        Assert.Equal(ErrorCodes.PathRefusedReparsePoint, Assert.Throws<WorkspacePathException>(() => workspace.OpenRead("link\\secret.txt")).Code);
        Assert.Equal(ErrorCodes.PathRefused, Assert.Throws<WorkspacePathException>(() => workspace.OpenRead("..\\outside\\secret.txt")).Code);
        Assert.NotEqual(ErrorCodes.Unspecified, Assert.Throws<WorkspacePathException>(() => workspace.OpenRead("sub")).Code);
    }

    [Fact]
    public void A_directory_of_the_workspace_has_a_final_path_and_nothing_else_does()
    {
        _workspace.Write(Path.Combine("src", "app", "main.cs"), "code");
        _workspace.Junction("link", _workspace.Outside);
        using WorkspaceHandle workspace = _workspace.Open();

        Assert.Equal(workspace.RootPath, workspace.DirectoryPath(null));
        Assert.Equal(Path.Combine(workspace.RootPath, "src", "app"), workspace.DirectoryPath("src/app"));
        Assert.Equal(Path.Combine(workspace.RootPath, "src", "app"), workspace.DirectoryPath("SRC\\APP"), ignoreCase: true);
        Assert.Equal(ErrorCodes.PathNotFound, Assert.Throws<WorkspacePathException>(() => workspace.DirectoryPath("src\\missing")).Code);
        Assert.Equal(ErrorCodes.PathRefusedReparsePoint, Assert.Throws<WorkspacePathException>(() => workspace.DirectoryPath("link")).Code);
        Assert.Equal(ErrorCodes.PathRefused, Assert.Throws<WorkspacePathException>(() => workspace.DirectoryPath("..")).Code);
        Assert.NotEqual(ErrorCodes.Unspecified, Assert.Throws<WorkspacePathException>(() => workspace.DirectoryPath("src\\app\\main.cs")).Code);
    }
}
