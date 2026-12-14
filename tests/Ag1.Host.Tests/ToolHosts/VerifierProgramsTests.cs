using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Host.ToolHosts;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// The programs verifiers run are resolved only inside the toolchain grants (design spec P4.4 contract 8; plan
/// revision 40, C2): in a granted directory or its <c>bin</c>, the first grant listed that holds a pinnable file
/// winning, each pinned by identity under <c>program:&lt;name&gt;</c>; nothing is taken from anywhere else.
/// </summary>
public sealed class VerifierProgramsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-verifier-programs-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Each_program_is_pinned_from_the_first_grant_that_holds_it_in_its_directory_or_its_bin()
    {
        string dotnetFile = Put("sdk", "dotnet.exe", "dotnet one");
        Put("sdk", "cargo.exe", "cargo one");
        Put("tools", Path.Combine("bin", "go.exe"), "go two");
        Put("tools", "cargo.exe", "cargo two");
        Put("tools", "npm.cmd", "@echo npm");
        Directory.CreateDirectory(Path.Combine(_root, "tools", "python.exe"));
        Put("elsewhere", "cmake.exe", "never granted");

        IReadOnlyList<InterpreterIdentity> programs = VerifierPrograms.Resolve([Grant("sdk"), Grant("tools"), Grant("empty")]);

        Assert.Equal(["program:dotnet.exe", "program:npm.cmd", "program:cargo.exe", "program:go.exe"], programs.Select(static program => program.Shell), StringComparer.Ordinal);
        InterpreterIdentity dotnet = programs[0];
        Assert.Equal(dotnetFile, dotnet.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal((new Sha256Digest(SHA256.HashData("dotnet one"u8)), (long)"dotnet one".Length), (dotnet.Sha256, dotnet.Size));
        Assert.NotEqual(0UL, dotnet.VolumeSerial);
        Assert.Equal(32, dotnet.FileId.Length);
        Assert.EndsWith(Path.Combine("sdk", "cargo.exe"), programs[2].Path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("tools", "bin", "go.exe"), programs[3].Path, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(VerifierPrograms.Resolve([]));
    }

    [Fact]
    public void A_file_that_cannot_be_pinned_is_passed_over_for_the_next_grant_and_otherwise_absent()
    {
        string held = Put("first", "dotnet.exe", "held open");
        Put("second", "dotnet.exe", "pinnable");
        string alone = Put("first", "go.exe", "held open too");

        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        using (new FileStream(alone, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            IReadOnlyList<InterpreterIdentity> programs = VerifierPrograms.Resolve([Grant("first"), Grant("second")]);

            InterpreterIdentity dotnet = Assert.Single(programs);
            Assert.EndsWith(Path.Combine("second", "dotnet.exe"), dotnet.Path, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(new Sha256Digest(SHA256.HashData("pinnable"u8)), dotnet.Sha256);
        }
    }

    [Fact]
    public void A_file_verifier_s_programs_are_pinned_by_name_inside_the_grants_and_no_name_that_is_not_a_bare_program_is_looked_for()
    {
        // Plan revision 45, R11: the names a .ag1s/verify.json verifier runs.
        Put("tools", "lint.exe", "lint");
        Put("tools", Path.Combine("bin", "fmt.cmd"), "@echo fmt");
        Put("tools", "notes.txt", "not a program");
        Put("tools", "evil.bat", "@echo no");

        IReadOnlyList<InterpreterIdentity> programs = VerifierPrograms.Resolve(
            [Grant("tools")],
            ["lint.exe", "fmt.cmd", "lint.exe", "notes.txt", "evil.bat", "..\\tools\\lint.exe", "C:lint.exe", ".exe", "absent.exe"]);

        Assert.Equal(["program:lint.exe", "program:fmt.cmd"], programs.Select(static program => program.Shell), StringComparer.Ordinal);
        Assert.Equal(new Sha256Digest(SHA256.HashData("lint"u8)), programs[0].Sha256);
        Assert.True(VerifierPrograms.IsProgramName("Build.EXE"));
        Assert.All(["a/b.exe", "a\\b.exe", "c:b.exe", "b.exe\0", ".exe", "b.bat", new string('a', 252) + ".exe"], static name => Assert.False(VerifierPrograms.IsProgramName(name), name));
        Assert.True(VerifierPrograms.IsProgramName(new string('a', 251) + ".exe"));
    }

    private ToolchainGrant Grant(string name)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return new ToolchainGrant(new WorkspaceId(1), path, "S-1-15-3-1", string.Empty);
    }

    /// <summary>Writes a file under the grant directory <paramref name="grant"/> and returns its final path.</summary>
    private string Put(string grant, string relative, string content)
    {
        string path = Path.Combine(_root, grant, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }
}
