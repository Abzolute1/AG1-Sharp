using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// The removal an undo makes of a file its change created (design spec P4.4 contract 18; plan revision 50, U3): a
/// file is removed only when its content is exactly what the caller expects; otherwise nothing is removed and no lock
/// file stays behind. A hostile path is refused as for every other operation (<see cref="RefusalTests"/>).
/// </summary>
public sealed class RemovalTests : IDisposable
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("created by the change");

    private readonly TestWorkspace _workspace = new();

    [Fact]
    public void A_file_is_removed_only_when_it_is_what_the_caller_expects()
    {
        _workspace.Write("made.txt", "created by the change");
        _workspace.Write(Path.Combine("dir", "kept.txt"), "kept");
        using WorkspaceHandle workspace = _workspace.Open();

        WorkspacePathException other = Assert.Throws<WorkspacePathException>(() => workspace.RemoveExpected("made.txt", Sha256Digest.Compute("something else"u8)));
        WorkspacePathException absent = Assert.Throws<WorkspacePathException>(() => workspace.RemoveExpected("never.txt", Sha256Digest.Compute(Content)));
        WorkspacePathException directory = Assert.Throws<WorkspacePathException>(() => workspace.RemoveExpected("dir", Sha256Digest.Compute(Content)));
        string[] before = TestWorkspace.NamesIn(_workspace.Root);
        workspace.RemoveExpected("made.txt", Sha256Digest.Compute(Content));

        Assert.Equal((ErrorCodes.PathCasMismatch, ErrorCodes.PathCasMismatch, ErrorCodes.PathWrongKind), (other.Code, absent.Code, directory.Code));
        Assert.Equal(["dir", "made.txt"], before);
        Assert.Equal(["dir"], TestWorkspace.NamesIn(_workspace.Root));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(_workspace.Root, "dir", "kept.txt")));
    }

    [Fact]
    public void A_file_another_program_holds_open_for_writing_is_not_removed()
    {
        string path = _workspace.Write("held.txt", "created by the change");
        using WorkspaceHandle workspace = _workspace.Open();
        using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            WorkspacePathException refused = Assert.Throws<WorkspacePathException>(() => workspace.RemoveExpected("held.txt", Sha256Digest.Compute(Content)));
            Assert.Equal(ErrorCodes.PathIoFailed, refused.Code);
        }

        Assert.True(File.Exists(path));
        Assert.Equal(["held.txt"], TestWorkspace.NamesIn(_workspace.Root));
    }

    public void Dispose() => _workspace.Dispose();
}
