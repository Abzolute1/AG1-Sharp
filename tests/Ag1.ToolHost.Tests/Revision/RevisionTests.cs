using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Revision;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost.Tests.Revision;

/// <summary>
/// The source revision (design spec P4.4 contract 9; plan revision 39, V1 to V4): one line per file not ignored,
/// sorted by the UTF-8 bytes of the path, each computed here from the bytes as the contract states it; the default
/// directories and <c>.ag1s/ignore</c>; the limits; a walk that would leave something out refused; the stat revision's
/// file id.
/// </summary>
public sealed class RevisionTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The content revision of <paramref name="files"/> as contract 9 states it.</summary>
    private static Sha256Digest Expected(params (string Path, string Content)[] files)
    {
        IEnumerable<string> lines = files
            .OrderBy(static file => Encoding.UTF8.GetBytes(file.Path), Utf8.Order)
            .Select(static file => file.Path + "\0" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file.Content))) + "\n");
        return new Sha256Digest(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines))));
    }

    private void Write(params (string Path, string Content)[] files)
    {
        foreach ((string path, string content) in files)
        {
            _bench.Files.Write(path.Replace('/', Path.DirectorySeparatorChar), content);
        }
    }

    private Task<WorkspaceRevision> ContentAsync(SourceLimits? limits = null) =>
        RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Content, limits ?? SourceLimits.Contract, Ct);

    [Fact]
    public async Task The_content_revision_hashes_one_line_per_file_sorted_by_the_utf8_bytes_of_the_path()
    {
        // a.txt sorts before a/x.cs by bytes ('.' is 0x2E, '/' 0x2F), though a walk would list the directory a first;
        // U+FF01 sorts before U+1F600 by UTF-8 bytes (EF before F0), though UTF-16 orders them the other way.
        (string, string)[] files = [("b.txt", "B"), ("a/x.cs", "X"), ("a.txt", "dot"), ("A.md", "# A"), ("é.txt", "accent"), ("z/y/w.txt", "deep"), ("\uFF01.txt", "wide"), ("\U0001F600.txt", "face")];
        Write(files);

        WorkspaceRevision revision = await ContentAsync();

        Assert.Equal(Expected(files), revision.Revision);
        Assert.Equal((8L, 1L + 1 + 3 + 3 + 6 + 4 + 4 + 4), (revision.FileCount, revision.Bytes));
    }

    /// <summary>2026-12-11: each file read whole is told to the progress the Host's wait rests on, with the bytes read so far; the revision is the same.</summary>
    [Fact]
    public async Task Each_file_read_for_a_content_revision_or_a_manifest_is_told_as_progress()
    {
        (string, string)[] files = [("a.txt", "one"), ("b/c.cs", "three"), ("d.cs", "fifteen bytes!!")];
        Write(files);
        var told = new List<(long Files, long Bytes)>();

        WorkspaceRevision revision = await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Content, Ct, (count, bytes) =>
        {
            told.Add((count, bytes));
            return ValueTask.CompletedTask;
        });

        Assert.Equal(Expected(files), revision.Revision);
        Assert.Equal([1L, 2L, 3L], told.Select(static step => step.Files));
        Assert.Equal(revision.Bytes, told[^1].Bytes);

        told.Clear();
        await ManifestCalculator.ComputeAsync(_bench.Workspace, ["**/*.cs"], Ct, (count, bytes) =>
        {
            told.Add((count, bytes));
            return ValueTask.CompletedTask;
        });
        Assert.Equal([(1L, 5L), (2L, 20L)], told);
    }

    [Fact]
    public async Task The_default_directories_are_left_out_only_where_their_tools_write_them_whatever_their_case_and_the_ignore_file_counts()
    {
        // Audit of 2026-12-02, G1 and G9: a default name hides a directory only beside the project file that makes it.
        (string, string)[] kept =
        [
            ("App.csproj", "<Project />"), ("src/a.cs", "a"), (".ag1s/ignore", "# nothing\n"), ("binary.txt", "not bin"),
            ("crate/Cargo.toml", "[package]"), ("crate/src/bin/main.rs", "fn main() {}"), ("crate/src/target/t.rs", "mod t;"),
            ("lib/dist/d.go", "package dist"), ("lib/coverage/c.go", "package coverage"), ("lib/node_modules/n.js", "no package.json beside it"),
            ("deep/bin/tool.sh", "no project beside it"), ("deep/build/b.py", "no Python project beside it"),
        ];
        Write(kept);
        Write(
            (".git/HEAD", "ref"), ("bin/x.dll", "x"), ("OBJ/upper.dll", "u"), ("TestResults/r.trx", "r"), ("crate/target/debug/c", "c"),
            ("web/package.json", "{}"), ("web/node_modules/m/i.js", "m"), ("web/coverage/lcov.info", "l"), ("web/dist/d.js", "d"),
            ("py/pyproject.toml", "[project]"), ("py/.venv/pyvenv.cfg", "v"), ("py/build/lib/x.py", "x"), ("dist/whl", "w"),
            (".vs/v", "v"), ("src/__pycache__/p.pyc", "p"), ("src/.pytest_cache/v", "p"), ("htmlcov/index.html", "h"), (".coverage", "c"));
        kept = [.. kept, ("web/package.json", "{}"), ("py/pyproject.toml", "[project]")];

        Assert.Equal(Expected(kept), (await ContentAsync()).Revision);
    }

    [Fact]
    public async Task A_root_cmake_project_leaves_its_build_trees_out_and_nothing_else_of_that_name()
    {
        (string, string)[] kept = [("CMakeLists.txt", "project(x)"), ("src/build/keep.c", "int k;"), ("src/out/keep.c", "int o;")];
        Write(kept);
        Write(("build/CMakeCache.txt", "c"), ("out/o.obj", "o"), ("cmake-build-debug/d.obj", "d"));

        Assert.Equal(Expected(kept), (await ContentAsync()).Revision);
    }

    [Fact]
    public async Task The_fingerprint_of_the_rules_changes_with_the_ignore_file_and_a_project_file_that_moves_a_default_but_not_with_build_output()
    {
        Write(("App.csproj", "<Project />"), ("crate/Cargo.toml", "[package]"), ("crate/src/bin/main.rs", "fn main() {}"));
        string first = await IgnoreRules.FingerprintAsync(_bench.Workspace, SourceLimits.Contract, Ct);

        // A build writes its output where the defaults already apply: the rules in force are the same.
        Write(("bin/Debug/App.dll", "x"), ("obj/project.assets.json", "{}"), ("crate/target/debug/c", "c"));
        Assert.Equal(first, await IgnoreRules.FingerprintAsync(_bench.Workspace, SourceLimits.Contract, Ct));

        // A project file beside src/bin would hide the crate's sources there: the rules in force are not the same.
        Write(("crate/src/Hide.csproj", "<Project />"));
        string moved = await IgnoreRules.FingerprintAsync(_bench.Workspace, SourceLimits.Contract, Ct);
        Assert.NotEqual(first, moved, StringComparer.Ordinal);

        Write((".ag1s/ignore", "crate/\n"));
        Assert.NotEqual(moved, await IgnoreRules.FingerprintAsync(_bench.Workspace, SourceLimits.Contract, Ct), StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_ignore_file_leaves_out_literal_directories_name_globs_at_any_depth_and_path_globs()
    {
        string ignore = "# generated output\n#keep.txt\n\ngenerated/\nsrc/gen/\n*.log\nsrc/*.tmp\r\n";
        (string, string)[] kept = [(".ag1s/ignore", ignore), ("src/deep/b.tmp", "kept: the glob is one level"), ("gen/c.cs", "kept: not src/gen"), ("src/a.cs", "a"), ("#keep.txt", "kept: a comment is no pattern")];
        Write(kept);
        Write(("generated/x.cs", "x"), ("src/gen/y.cs", "y"), ("build.log", "l"), ("src/deep/run.LOG", "l"), ("src/a.tmp", "t"));

        Assert.Equal(Expected(kept), (await ContentAsync()).Revision);
    }

    [Theory]
    [InlineData("invalid utf8")]
    [InlineData("1001 patterns")]
    [InlineData("a long pattern")]
    public async Task An_ignore_file_that_is_not_utf8_or_breaks_a_limit_refuses_the_revision(string fault)
    {
        byte[] content = fault switch
        {
            "invalid utf8" => [0x2A, 0x2E, 0xFF, 0x0A],
            "1001 patterns" => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 1_001).Select(static n => $"f{n}.txt\n"))),
            _ => Encoding.UTF8.GetBytes(new string('p', 261) + "\n"),
        };
        Write(("a.txt", "a"));
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, ".ag1s"));
        _bench.Put(Path.Combine(".ag1s", "ignore"), content);

        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => ContentAsync());

        Assert.Equal(ErrorCodes.IgnoreFileInvalid, refused.Code);
    }

    [Fact]
    public async Task Past_either_limit_the_revision_is_refused_and_the_stat_revision_reads_no_bytes()
    {
        Write(("a.txt", "aaaa"), ("b.txt", "bbbb"), ("c.txt", "cccc"));

        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, (await Assert.ThrowsAsync<ToolException>(() => ContentAsync(new SourceLimits(2, 1_000)))).Code);
        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, (await Assert.ThrowsAsync<ToolException>(() => ContentAsync(new SourceLimits(10, 11)))).Code);
        Assert.Equal(3, (await ContentAsync(new SourceLimits(3, 12))).FileCount);

        // stat mode reads no content: the byte limit is not its; the file limit is.
        Assert.Equal(3, (await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, new SourceLimits(3, 1), Ct)).FileCount);
        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, (await Assert.ThrowsAsync<ToolException>(() => RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, new SourceLimits(2, 1_000), Ct))).Code);
        Assert.Equal((200_000, 2L * 1024 * 1024 * 1024), (SourceLimits.Contract.Files, SourceLimits.Contract.Bytes));
    }

    [Fact]
    public async Task A_walk_that_would_leave_a_directory_out_is_refused()
    {
        // 31 directories deep is counted; 32 is too deep.
        string allowed = string.Join('/', Enumerable.Range(1, 31).Select(static n => $"d{n}"));
        Write((allowed + "/deepest.txt", "x"));
        Assert.Equal(1, (await ContentAsync()).FileCount);
        string deep = string.Join('/', Enumerable.Range(1, 32).Select(static n => $"d{n}"));
        Write((deep + "/too-deep.txt", "x"));

        ToolException tooDeep = await Assert.ThrowsAsync<ToolException>(() => ContentAsync());
        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, tooDeep.Code);
        Assert.Contains("deeper than 32 levels", tooDeep.Message, StringComparison.Ordinal);

        Directory.Delete(Path.Combine(_bench.Files.Root, "d1"), recursive: true);
        string crowded = Path.Combine(_bench.Files.Root, "crowded");
        Directory.CreateDirectory(crowded);
        for (int n = 0; n <= 10_000; n++)
        {
            await File.WriteAllBytesAsync(Path.Combine(crowded, $"f{n}"), [], Ct);
        }

        ToolException tooMany = await Assert.ThrowsAsync<ToolException>(() => ContentAsync());
        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, tooMany.Code);
        Assert.Contains("crowded cannot be listed", tooMany.Message, StringComparison.Ordinal);

        // The root itself with more than 10,000 entries is refused the same way.
        foreach (string file in Directory.EnumerateFiles(crowded))
        {
            File.Move(file, Path.Combine(_bench.Files.Root, Path.GetFileName(file)));
        }

        Directory.Delete(crowded);
        ToolException rootTooMany = await Assert.ThrowsAsync<ToolException>(() => ContentAsync());
        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, rootTooMany.Code);
        Assert.Contains("the directory . cannot be listed", rootTooMany.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_link_is_neither_entered_nor_counted()
    {
        (string, string)[] kept = [("a.txt", "a")];
        Write(kept);
        _bench.PutOutside("secret.txt", "OUTSIDE");
        _bench.Files.Junction("link", _bench.Files.Outside);

        Assert.Equal(Expected(kept), (await ContentAsync()).Revision);
    }

    [Fact]
    public async Task The_stat_revision_sees_a_replaced_file_that_content_cannot_and_needs_no_read_access()
    {
        Write(("a.txt", "same"));
        string path = Path.Combine(_bench.Files.Root, "a.txt");
        DateTime written = File.GetLastWriteTimeUtc(path);
        WorkspaceRevision contentBefore = await ContentAsync();
        WorkspaceRevision statBefore = await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, Ct);

        // The same bytes, size and time, in another file: only the file id differs.
        File.Delete(path);
        await File.WriteAllTextAsync(path, "same", Ct);
        File.SetLastWriteTimeUtc(path, written);

        Assert.Equal(contentBefore.Revision, (await ContentAsync()).Revision);
        WorkspaceRevision replaced = await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, Ct);
        Assert.NotEqual(statBefore.Revision, replaced.Revision);

        // The same file, its time put back, one byte longer: only the size differs.
        await File.AppendAllTextAsync(path, "!", Ct);
        File.SetLastWriteTimeUtc(path, written);
        Assert.NotEqual(replaced.Revision, (await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, Ct)).Revision);
        await File.WriteAllTextAsync(path, "same", Ct);
        File.SetLastWriteTimeUtc(path, written);

        // A file locked against reading still has a stat line; its content cannot be certified.
        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(1, (await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, Ct)).FileCount);
        await Assert.ThrowsAnyAsync<Ag1Exception>(() => ContentAsync());
    }

    [Fact]
    public async Task The_stat_revision_hashes_each_file_s_size_last_write_and_identity_as_contract_9_states_it()
    {
        // Plan revision 59, M3b: the file id comes from the listing, and is the one the file's own handle gives.
        (string, string)[] files = [("b.txt", "B"), ("a/x.cs", "XX"), ("a.txt", "dot"), ("z/y/w.txt", "deep"), ("\U0001F600.txt", "face")];
        Write(files);

        WorkspaceRevision revision = await RevisionCalculator.ComputeAsync(_bench.Workspace, WorkspaceRevisionMode.Stat, Ct);

        IEnumerable<string> lines = files
            .OrderBy(static file => Encoding.UTF8.GetBytes(file.Item1), Utf8.Order)
            .Select(file =>
            {
                string path = Path.Combine(_bench.Files.Root, file.Item1.Replace('/', Path.DirectorySeparatorChar));
                (ulong volume, UInt128 id) = _bench.Workspace.IdentityOf(file.Item1);
                Assert.NotEqual(UInt128.Zero, id);
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{file.Item1}\0{new FileInfo(path).Length}\0{File.GetLastWriteTimeUtc(path).ToFileTimeUtc()}\0{volume:x16}:{id:x32}\n");
            });
        Assert.Equal(new Sha256Digest(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines)))), revision.Revision);
        Assert.Equal((5L, 1L + 2 + 3 + 4 + 4), (revision.FileCount, revision.Bytes));
    }

    [Fact]
    public async Task A_subdirectory_that_cannot_be_opened_is_refused_as_one_that_cannot_be_listed_in_both_modes()
    {
        // Plan revision 59, M3a: the walk opens a subdirectory itself; one it cannot open leaves files out, so it refuses.
        Write(("a.txt", "a"), ("closed/b.txt", "b"));
        var closed = new DirectoryInfo(Path.Combine(_bench.Files.Root, "closed"));
        var deny = new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
        System.Security.AccessControl.DirectorySecurity security = closed.GetAccessControl();
        security.AddAccessRule(deny);
        closed.SetAccessControl(security);
        try
        {
            foreach (WorkspaceRevisionMode mode in (WorkspaceRevisionMode[])[WorkspaceRevisionMode.Content, WorkspaceRevisionMode.Stat])
            {
                ToolException refused = await Assert.ThrowsAsync<ToolException>(() => RevisionCalculator.ComputeAsync(_bench.Workspace, mode, Ct));
                Assert.Equal(ErrorCodes.SourceTooLargeToCertify, refused.Code);
                Assert.Contains("the directory closed cannot be listed", refused.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            security.RemoveAccessRule(deny);
            closed.SetAccessControl(security);
        }
    }

    /// <summary>The order of UTF-8 byte strings.</summary>
    private sealed class Utf8 : IComparer<byte[]>
    {
        public static readonly Utf8 Order = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
