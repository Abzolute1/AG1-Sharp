using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Design spec AC-3.08, P3.4 contract 8: the file tools. A change is made only to a file in the state the
/// call expects; receipts carry the digests before and after; the image of the file before restores it exactly;
/// and no hostile path gets through the tool interface.
/// </summary>
public sealed class FileTests : IDisposable
{
    private const string Source = "alpha\nbeta\ngamma\n";

    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static string Hex(string content) => ExpectedDigest.Hex(Sha256Digest.Compute(Encoding.UTF8.GetBytes(content)));

    private static string Quote(string text) => JsonSerializer.Serialize(text, StringJson.Default.String);

    private string Disk(string relativePath) => File.ReadAllText(Path.Combine(_bench.Files.Root, relativePath));

    [Fact]
    public async Task Read_returns_numbered_lines_the_digest_of_the_whole_file_and_where_to_continue()
    {
        _bench.Files.Write("notes.txt", Source);

        ToolRun whole = await _bench.RunAsync("read", """{"path":"notes.txt"}""");
        ToolRun part = await _bench.RunAsync("read", """{"path":"notes.txt","offset":2,"limit":1}""");

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (whole.Status, whole.Receipt.Effect));
        Assert.Equal(new ReadData("notes.txt", Hex(Source), 17, 1, 3, 3, Truncated: false, NextOffset: null, "     1\talpha\n     2\tbeta\n     3\tgamma\n", "utf-8"), whole.Data<ReadData>());
        Assert.Equal($"path: notes.txt\nsha256: {Hex(Source)}\nlines 1-3 of 3\n     1\talpha\n     2\tbeta\n     3\tgamma\n", whole.Text);
        Assert.Equal(("     2\tbeta\n", 2, 3, Hex(Source)), (part.Data<ReadData>().Text, part.Data<ReadData>().FirstLine, part.Data<ReadData>().NextOffset, part.Data<ReadData>().Sha256));
        Assert.Empty(whole.Streams);
    }

    [Fact]
    public async Task Read_handles_a_file_larger_than_one_read_and_stays_within_its_budget()
    {
        string line = new string('x', 99) + "\n";
        string big = string.Concat(Enumerable.Repeat(line, 90_000));
        _bench.Files.Write("big.txt", big);

        ToolRun run = await _bench.RunAsync("read", """{"path":"big.txt","offset":89990}""");
        ToolRun first = await _bench.RunAsync("read", """{"path":"big.txt"}""");

        ReadData tail = run.Data<ReadData>();
        Assert.Equal((9_000_000L, Hex(big), 89_990, 11, 90_000, false), (tail.Bytes, tail.Sha256, tail.FirstLine, tail.LineCount, tail.TotalLines, tail.Truncated));
        Assert.True(Encoding.UTF8.GetByteCount(first.Text) <= 56 * 1024);
        Assert.True(first.Data<ReadData>().LineCount is > 400 and < 600);
        Assert.Equal((true, first.Data<ReadData>().LineCount + 1), (first.Data<ReadData>().Truncated, first.Data<ReadData>().NextOffset));
    }

    [Fact]
    public async Task Read_refuses_a_file_that_is_not_text_a_directory_and_a_file_that_does_not_exist()
    {
        _bench.Put("image.bin", [0x89, 0x50, 0x4E, 0x47, 0x00, 0x01]);
        _bench.Files.Write(Path.Combine("src", "a.txt"), "a");

        ToolRun binary = await _bench.RunAsync("read", """{"path":"image.bin"}""");
        ToolRun missing = await _bench.RunAsync("read", """{"path":"nope.txt"}""");
        ToolRun directory = await _bench.RunAsync("read", """{"path":"src"}""");

        Assert.Equal((ToolStatus.Failed, ErrorCodes.FileNotText.Value), (binary.Status, binary.ErrorCode));
        // What write asks for to replace it is in the refusal.
        Assert.Contains($"6 bytes, sha256 {ExpectedDigest.Hex(Sha256Digest.Compute([0x89, 0x50, 0x4E, 0x47, 0x00, 0x01]))}", binary.Text, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Failed, ErrorCodes.PathNotFound.Value), (missing.Status, missing.ErrorCode));
        Assert.Equal(ToolStatus.Failed, directory.Status);
        Assert.StartsWith("error: Validation (AG1-PTH-005): ", missing.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ls_lists_names_kinds_and_sizes_and_descends_only_as_far_as_asked()
    {
        _bench.Files.Write("readme.md", "12345");
        _bench.Files.Write(Path.Combine("src", "app", "main.cs"), "code");
        _bench.Files.Write(Path.Combine("src", "lib.cs"), "lib");
        _bench.Files.Junction("link", _bench.Files.Outside);

        ToolRun one = await _bench.RunAsync("ls", "{}");
        ToolRun three = await _bench.RunAsync("ls", """{"depth":3}""");
        ToolRun sub = await _bench.RunAsync("ls", """{"path":"src"}""");

        Assert.Equal([new LsEntry("link", "link", 0), new LsEntry("readme.md", "file", 5), new LsEntry("src", "dir", 0)], one.Data<LsData>().Entries);
        Assert.Equal(
            ["link", "readme.md", "src", "src/app", "src/app/main.cs", "src/lib.cs"],
            three.Data<LsData>().Entries.Select(static entry => entry.Name),
            StringComparer.Ordinal);
        Assert.Equal(("src", false), (sub.Data<LsData>().Path, sub.Data<LsData>().Truncated));
        Assert.Equal("src: 2 entries\ndir   app/\nfile  lib.cs  3\n", sub.Text);
        Assert.Equal(ErrorCodes.PathRefusedReparsePoint.Value, (await _bench.RunAsync("ls", """{"path":"link"}""")).ErrorCode);
    }

    [Fact]
    public async Task Ls_of_a_folder_that_does_not_exist_answers_so_and_is_not_a_failed_call()
    {
        // The two-hour run of 2026-12-11 counted seven ls calls on a folder that did not exist (AG1-PTH-005) among its failed calls.
        _bench.Files.Write(Path.Combine("src", "lib.cs"), "lib");

        ToolRun missing = await _bench.RunAsync("ls", """{"path":"bin"}""");
        ToolRun deeper = await _bench.RunAsync("ls", """{"path":"src/gone/deeper","depth":2}""");

        Assert.Equal(ToolStatus.Succeeded, missing.Status);
        Assert.Equal(("bin", true, 0), (missing.Data<LsData>().Path, missing.Data<LsData>().Missing, missing.Data<LsData>().Entries.Count));
        Assert.Equal("bin: does not exist; nothing was listed. List its parent folder to see what is there.\n", missing.Text);
        Assert.Equal((ToolStatus.Succeeded, true), (deeper.Status, deeper.Data<LsData>().Missing));
        Assert.False((await _bench.RunAsync("ls", """{"path":"src"}""")).Data<LsData>().Missing);
    }

    [Fact]
    public async Task Ls_cuts_a_listing_that_does_not_fit_its_budget_and_says_so()
    {
        foreach (int index in Enumerable.Range(0, 1_500))
        {
            _bench.Files.Write($"file-with-a-rather-long-name-{index:D4}.txt", string.Empty);
        }

        ToolRun run = await _bench.RunAsync("ls", "{}");

        Assert.True(run.Data<LsData>().Truncated);
        Assert.InRange(run.Data<LsData>().Entries.Count, 300, 1_499);
        Assert.True(Encoding.UTF8.GetByteCount(run.Text) <= 24 * 1024);
        Assert.Contains("more were not listed", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Write_with_absent_creates_the_file_and_its_directories_and_reports_both_digests()
    {
        ToolRun run = await _bench.RunAsync("write", """{"path":"docs/new/intro.md","content":"# Intro\n","expectedSha256":"absent"}""");

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed), (run.Status, run.Receipt.Effect));
        Assert.Equal("# Intro\n", Disk(Path.Combine("docs", "new", "intro.md")));
        Assert.Equal(new TargetChange("docs/new/intro.md", null, Sha256Digest.Compute("# Intro\n"u8)), run.Receipt.Target);
        Assert.Equal(new WriteData(Preview: false, Created: true, Bytes: 8), run.Data<WriteData>());
        Assert.Equal("--- /dev/null\n+++ b/docs/new/intro.md\n@@ -0,0 +1,1 @@\n+# Intro\n", Encoding.UTF8.GetString(run.Streams[ToolStreams.Diff]));
        Assert.DoesNotContain(ToolStreams.Before, run.Streams.Keys, StringComparer.Ordinal);
        Assert.Equal($"wrote docs/new/intro.md: 8 bytes, new file\nbefore: absent\nafter: {Hex("# Intro\n")}\n", run.Text);
    }

    [Fact]
    public async Task Write_with_absent_fails_when_the_file_exists_and_changes_nothing()
    {
        _bench.Files.Write("notes.txt", Source);

        ToolRun run = await _bench.RunAsync("write", """{"path":"notes.txt","content":"replaced","expectedSha256":"absent"}""");

        Assert.Equal((ToolStatus.Failed, ErrorCodes.PathCasMismatch.Value, ErrorClass.Conflict, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Error!.Class, run.Receipt.Effect));
        Assert.Equal(Source, Disk("notes.txt"));
        Assert.Equal(new TargetChange("notes.txt", Sha256Digest.Compute(Encoding.UTF8.GetBytes(Source)), null), run.Receipt.Target);
        Assert.Contains($"current sha256 of notes.txt: {Hex(Source)}", run.Text, StringComparison.Ordinal);
        Assert.Empty(run.Streams);
    }

    [Fact]
    public async Task Write_with_a_digest_that_is_not_the_files_is_a_conflict_that_names_the_current_digest()
    {
        _bench.Files.Write("notes.txt", Source);

        ToolRun stale = await _bench.RunAsync("write", "{\"path\":\"notes.txt\",\"content\":\"x\",\"expectedSha256\":\"" + Hex("an older version") + "\"}");
        ToolRun gone = await _bench.RunAsync("write", "{\"path\":\"missing.txt\",\"content\":\"x\",\"expectedSha256\":\"" + Hex("anything") + "\"}");

        Assert.Equal((ErrorCodes.PathCasMismatch.Value, Source), (stale.ErrorCode, Disk("notes.txt")));
        Assert.Contains($"found {Hex(Source)}", stale.Receipt.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.PathCasMismatch.Value, gone.ErrorCode);
        Assert.Contains("found absent", gone.Receipt.Error!.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_bench.Files.Root, "missing.txt")));
    }

    [Fact]
    public async Task Write_replaces_a_file_and_the_image_before_restores_it_exactly()
    {
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("line one\r\nline two — é\r\n")];
        _bench.Put("doc.txt", original);
        string expected = ExpectedDigest.Hex(Sha256Digest.Compute(original));

        ToolRun run = await _bench.RunAsync("write", "{\"path\":\"doc.txt\",\"content\":\"new\\n\",\"expectedSha256\":\"" + expected + "\"}");

        // The file keeps its byte order mark and its CRLF endings (audit T7).
        byte[] written = [0xEF, 0xBB, 0xBF, .. "new\r\n"u8];
        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(written, _bench.Bytes("doc.txt"));
        Assert.Equal(original, run.Streams[ToolStreams.Before]);
        Assert.Equal(new StreamSummary(ToolStreams.Before, original.Length, Sha256Digest.Compute(original)), run.Receipt.FindStream(ToolStreams.Before));
        Assert.Equal(new TargetChange("doc.txt", Sha256Digest.Compute(original), Sha256Digest.Compute(written)), run.Receipt.Target);

        // Putting the image back gives the file its old digest, which is what an undo will rely on.
        _bench.Put("doc.txt", run.Streams[ToolStreams.Before]);
        Assert.Equal(expected, (await _bench.RunAsync("read", """{"path":"doc.txt"}""")).Data<ReadData>().Sha256);
    }

    [Fact]
    public async Task Replacing_an_empty_file_records_its_digest_without_an_unsent_stream()
    {
        _bench.Put("empty.txt", []);
        ToolRun run = await _bench.RunAsync("write", $$"""{"path":"empty.txt","content":"hello","expectedSha256":"{{Hex(string.Empty)}}"}""");

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed), (run.Status, run.Receipt.Effect));
        Assert.Equal("hello"u8.ToArray(), _bench.Bytes("empty.txt"));
        Assert.Equal(Sha256Digest.Compute([]), run.Receipt.Target!.Before);
        Assert.Null(run.Receipt.FindStream(ToolStreams.Before));
        Assert.DoesNotContain(ToolStreams.Before, run.Streams.Keys, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("hello\n", "hello\n")]
    [InlineData("hello\r\n", "hello\n")]
    public async Task Identical_bytes_are_acknowledged_without_replacing_the_file(string original, string requested)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(original);
        _bench.Put("already.txt", bytes);
        string arguments = $$"""{"path":"already.txt","content":{{Quote(requested)}},"expectedSha256":"{{Hex(original)}}"}""";
        ToolRun run = await _bench.RunAsync("write", arguments);

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (run.Status, run.Receipt.Effect));
        Assert.Equal(new TargetChange("already.txt", Sha256Digest.Compute(bytes), Sha256Digest.Compute(bytes)), run.Receipt.Target);
        Assert.Empty(run.Streams);
        Assert.Empty(run.Receipt.Streams);
        Assert.Equal(bytes, _bench.Bytes("already.txt"));
        Assert.Contains("unchanged", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Creating_an_empty_file_is_a_change_and_replacing_with_the_wrong_digest_still_conflicts()
    {
        ToolRun created = await _bench.RunAsync("write", """{"path":"new.txt","content":"","expectedSha256":"absent"}""");
        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed), (created.Status, created.Receipt.Effect));
        Assert.Null(created.Receipt.Target!.Before);
        Assert.Empty(_bench.Bytes("new.txt"));

        ToolRun duplicate = await _bench.RunAsync("write", """{"path":"new.txt","content":"","expectedSha256":"absent"}""");
        Assert.Equal(ErrorCodes.PathCasMismatch.Value, duplicate.ErrorCode);
        Assert.Equal(EffectCertainty.None, duplicate.Receipt.Effect);
    }

    [Fact]
    public async Task A_preview_computes_the_change_without_making_it_in_either_tier()
    {
        _bench.Files.Write("notes.txt", Source);
        string arguments = "{\"path\":\"notes.txt\",\"content\":\"alpha\\nBETA\\ngamma\\n\",\"expectedSha256\":\"" + Hex(Source) + "\",\"preview\":true}";

        ToolRun readOnly = await _bench.RunAsync("write", arguments, ContainmentTier.ReadOnly);
        ToolRun writable = await _bench.RunAsync("write", arguments, ContainmentTier.Write);

        foreach (ToolRun run in (ToolRun[])[readOnly, writable])
        {
            Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (run.Status, run.Receipt.Effect));
            Assert.Equal(new TargetChange("notes.txt", Sha256Digest.Compute(Encoding.UTF8.GetBytes(Source)), Sha256Digest.Compute("alpha\nBETA\ngamma\n"u8)), run.Receipt.Target);
            Assert.Equal("--- a/notes.txt\n+++ b/notes.txt\n@@ -1,3 +1,3 @@\n alpha\n-beta\n+BETA\n gamma\n", Encoding.UTF8.GetString(run.Streams[ToolStreams.Diff]));
            Assert.Equal([ToolStreams.Diff], run.Streams.Keys, StringComparer.Ordinal);
            Assert.True(run.Data<WriteData>().Preview);
            Assert.StartsWith("would write notes.txt: ", run.Text, StringComparison.Ordinal);
        }

        Assert.Equal(Source, Disk("notes.txt"));
    }

    [Fact]
    public async Task The_read_only_tier_refuses_to_make_a_change()
    {
        _bench.Files.Write("notes.txt", Source);

        ToolRun write = await _bench.RunAsync("write", "{\"path\":\"notes.txt\",\"content\":\"x\",\"expectedSha256\":\"" + Hex(Source) + "\"}", ContainmentTier.ReadOnly);
        ToolRun edit = await _bench.RunAsync("edit", "{\"path\":\"notes.txt\",\"expectedSha256\":\"" + Hex(Source) + "\",\"edits\":[{\"oldText\":\"beta\",\"newText\":\"B\"}]}", ContainmentTier.ReadOnly);

        Assert.Equal((ErrorCodes.PathAccessDenied.Value, ErrorCodes.PathAccessDenied.Value), (write.ErrorCode, edit.ErrorCode));
        Assert.Equal((EffectCertainty.None, EffectCertainty.None), (write.Receipt.Effect, edit.Receipt.Effect));
        Assert.Equal(Source, Disk("notes.txt"));
    }

    [Fact]
    public async Task Edit_replaces_exact_text_and_reports_the_digests_the_diff_and_the_image_before()
    {
        _bench.Files.Write("notes.txt", Source);
        const string After = "alpha\nBETA\ngamma\n";

        ToolRun run = await _bench.RunAsync("edit", "{\"path\":\"notes.txt\",\"expectedSha256\":\"" + Hex(Source) + "\",\"edits\":[{\"oldText\":\"beta\",\"newText\":\"BETA\"}]}");

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed, After), (run.Status, run.Receipt.Effect, Disk("notes.txt")));
        Assert.Equal(new TargetChange("notes.txt", Sha256Digest.Compute(Encoding.UTF8.GetBytes(Source)), Sha256Digest.Compute(Encoding.UTF8.GetBytes(After))), run.Receipt.Target);
        Assert.Equal(Source, Encoding.UTF8.GetString(run.Streams[ToolStreams.Before]));
        EditData data = run.Data<EditData>();
        Assert.Equal((false, 17L, 1, false, -1), (data.Preview, data.Bytes, data.Replacements, data.DiffTruncated, data.FailedEdit));
        Assert.Equal(data.Diff, Encoding.UTF8.GetString(run.Streams[ToolStreams.Diff]));
        Assert.Equal(
            $"edited notes.txt: 1 replacements, 17 bytes\nbefore: {Hex(Source)}\nafter: {Hex(After)}\n--- a/notes.txt\n+++ b/notes.txt\n@@ -1,3 +1,3 @@\n alpha\n-beta\n+BETA\n gamma\n",
            run.Text);
    }

    [Fact]
    public async Task Edit_that_finds_no_exact_match_changes_nothing_and_advises_where_the_text_nearly_is()
    {
        _bench.Files.Write("code.cs", "if (ready)\n{\n    Start();\n}\n");
        string digest = Hex("if (ready)\n{\n    Start();\n}\n");

        ToolRun run = await _bench.RunAsync("edit", "{\"path\":\"code.cs\",\"expectedSha256\":\"" + digest + "\",\"edits\":[{\"oldText\":\"{\\n  Start( );\\n}\",\"newText\":\"{ }\"}]}");

        Assert.Equal((ToolStatus.Failed, ErrorCodes.EditNoMatch.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Equal("if (ready)\n{\n    Start();\n}\n", Disk("code.cs"));
        Assert.Equal((0, new EditCandidate(2, "{\n    Start();\n}")), (run.Data<EditData>().FailedEdit, Assert.Single(run.Data<EditData>().Candidates)));
        Assert.Contains("line 2:\n{\n    Start();\n}\n", run.Text, StringComparison.Ordinal);
        Assert.Contains($"current sha256 of code.cs: {digest}", run.Text, StringComparison.Ordinal);
        Assert.Empty(run.Streams);
    }

    [Fact]
    public async Task Edit_keeps_windows_line_endings_and_a_byte_order_mark()
    {
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("one\r\ntwo\r\nthree\r\n")];
        _bench.Put("win.txt", original);

        ToolRun run = await _bench.RunAsync("edit", "{\"path\":\"win.txt\",\"expectedSha256\":\"" + ExpectedDigest.Hex(Sha256Digest.Compute(original)) + "\",\"edits\":[{\"oldText\":\"two\\nthree\",\"newText\":\"2\\n3\\n4\"}]}");

        byte[] expected = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("one\r\n2\r\n3\r\n4\r\n")];
        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(expected, _bench.Bytes("win.txt"));
        Assert.Equal(Sha256Digest.Compute(expected), run.Receipt.Target!.After);
    }

    [Fact]
    public async Task Edit_refuses_a_stale_digest_a_missing_file_and_a_file_that_is_not_text()
    {
        _bench.Files.Write("notes.txt", Source);
        _bench.Put("data.bin", [0x01, 0x00, 0x02]);
        string edits = "\"edits\":[{\"oldText\":\"a\",\"newText\":\"b\"}]";

        ToolRun stale = await _bench.RunAsync("edit", "{\"path\":\"notes.txt\",\"expectedSha256\":\"" + Hex("old") + "\"," + edits + "}");
        ToolRun missing = await _bench.RunAsync("edit", "{\"path\":\"nope.txt\",\"expectedSha256\":\"" + Hex("old") + "\"," + edits + "}");
        ToolRun binary = await _bench.RunAsync("edit", "{\"path\":\"data.bin\",\"expectedSha256\":\"" + ExpectedDigest.Hex(Sha256Digest.Compute([0x01, 0x00, 0x02])) + "\"," + edits + "}");

        Assert.Equal((ErrorCodes.PathCasMismatch.Value, ErrorCodes.PathCasMismatch.Value, ErrorCodes.FileNotText.Value), (stale.ErrorCode, missing.ErrorCode, binary.ErrorCode));
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(Source)), stale.Receipt.Target!.Before);
        Assert.Null(missing.Receipt.Target!.Before);
        Assert.Equal(Source, Disk("notes.txt"));
    }

    [Fact]
    public async Task A_large_diff_is_whole_in_its_stream_and_cut_at_a_line_in_the_result()
    {
        string before = string.Concat(Enumerable.Range(0, 4_000).Select(static n => $"value {n:D5} = old\n"));
        _bench.Files.Write("table.txt", before);

        ToolRun run = await _bench.RunAsync("edit", "{\"path\":\"table.txt\",\"expectedSha256\":\"" + Hex(before) + "\",\"edits\":[{\"oldText\":\"= old\",\"newText\":\"= new\",\"replaceAll\":true}]}");

        EditData data = run.Data<EditData>();
        string whole = Encoding.UTF8.GetString(run.Streams[ToolStreams.Diff]);
        Assert.Equal((ToolStatus.Succeeded, 4_000, true), (run.Status, data.Replacements, data.DiffTruncated));
        Assert.True(whole.Length > 150_000);
        Assert.Equal(4_000, whole.Split('\n').Count(static line => line.StartsWith('+') && line.EndsWith("= new", StringComparison.Ordinal)));
        Assert.StartsWith(data.Diff, whole, StringComparison.Ordinal);
        Assert.EndsWith("\n", data.Diff, StringComparison.Ordinal);
        Assert.True(Encoding.UTF8.GetByteCount(run.Text) <= 56 * 1024);
        Assert.EndsWith("[the diff is cut here; the whole diff is stored with the result]\n", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_hostile_path_is_refused_by_every_tool_and_nothing_outside_the_workspace_changes()
    {
        _bench.Files.Write("inside.txt", "inside");
        _bench.Files.Write("LongFileNameForAlias.txt", "aliased file");
        _bench.Files.Write(Path.Combine("LongDirectoryName", "inner.txt"), "aliased directory");
        _bench.PutOutside("secret.txt", "OUTSIDE");
        _bench.Files.Junction("link", _bench.Files.Outside);
        _bench.Files.Junction(Path.Combine("nested", "link"), _bench.Files.Outside);
        string[] outsideBefore = TestWorkspace.NamesIn(_bench.Files.Outside);
        IReadOnlyList<(string Id, string Path, PathRefusal Refusal)> hostile = HostilePaths.Load();

        Assert.Equal(50, hostile.Count);
        foreach ((string id, string path, PathRefusal refusal) in hostile)
        {
            string quoted = Quote(path);
            string first = Path.Combine(_bench.Files.Root, path.Split('/')[0]);
            bool aliasAbsent = refusal == PathRefusal.Alias && !File.Exists(first) && !Directory.Exists(first);
            var calls = new List<(string Tool, string Arguments)>
            {
                ("read", $$"""{"path":{{quoted}}}"""),
                ("ls", $$"""{"path":{{quoted}}}"""),
                ("grep", $$"""{"pattern":"OUTSIDE","path":{{quoted}}}"""),
                ("find", $$"""{"glob":"*","path":{{quoted}}}"""),
                ("edit", $$"""{"path":{{quoted}},"expectedSha256":"{{Hex("OUTSIDE")}}","edits":[{"oldText":"OUTSIDE","newText":"x"}]}"""),
                ("shell", $$"""{"command":"cd","shell":"cmd","cwd":{{quoted}}}"""),
            };
            if (!aliasAbsent)
            {
                // Where the volume makes no 8.3 names a short name is an ordinary name, and writing it is an ordinary write.
                calls.Add(("write", $$"""{"path":{{quoted}},"content":"planted","expectedSha256":"absent"}"""));
                calls.Add(("write", $$"""{"path":{{quoted}},"content":"planted","expectedSha256":"{{Hex("OUTSIDE")}}"}"""));
            }

            foreach ((string tool, string arguments) in calls)
            {
                ToolRun run = await _bench.RunAsync(tool, arguments);
                Assert.True(run.Status == ToolStatus.Failed, $"{id}: {tool} did not fail: {run.Text}");
                Assert.True(run.Receipt.Effect == EffectCertainty.None, $"{id}: {tool} claims an effect");
                Assert.DoesNotContain("OUTSIDE", run.Text, StringComparison.Ordinal);
            }
        }

        Assert.Equal(outsideBefore, TestWorkspace.NamesIn(_bench.Files.Outside));
        Assert.Equal("OUTSIDE", _bench.Outside("secret.txt"));
        Assert.Equal("inside", Disk("inside.txt"));
    }
}
