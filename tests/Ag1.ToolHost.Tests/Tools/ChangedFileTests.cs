using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The family of refusals that sent a weak model to the shell in the head-to-head sprint of 2026-12-11: an edit of a file that changed
/// since the session saw it (by the model's own shell command, a formatter or a test run), old text that read showed one way and the file
/// holds another (line endings, a byte order mark, tabs, a final line break, characters that are not ASCII), and a path spelled another way.
/// </summary>
public sealed class ChangedFileTests : IDisposable
{
    private const string Seen = "import { a } from './a.mjs';\n\ntest('one', () => {\n  assert.equal(e.message, 'x');\n});\n\ntest('two', () => {\n  assert.equal(e.message, 'y');\n});\n";

    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static string Hex(string content) => ExpectedDigest.Hex(Sha256Digest.Compute(Encoding.UTF8.GetBytes(content)));

    private string Disk(string relativePath) => File.ReadAllText(Path.Combine(_bench.Files.Root, relativePath));

    private static string Edit(string path, string expected, string oldText, string newText, string more = "") =>
        $$"""{"path":"{{path}}","expectedSha256":"{{expected}}","edits":[{"oldText":{{Json(oldText)}},"newText":{{Json(newText)}}}]{{more}}}""";

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text, StringJson.Default.String);

    /// <summary>
    /// The sprint's refusal (request 43): the model's own shell command changed the file, and its edit of a place it saw was refused
    /// twice. Now the dry run finds each old text once and the edit is made in the state the dry run found; the receipt records the
    /// state it was made on and the one the call expected.
    /// </summary>
    [Fact]
    public async Task An_edit_whose_old_text_occurs_once_in_a_file_changed_since_it_was_read_is_made_where_the_dry_run_found_it()
    {
        string changed = Seen.Replace("e.message, 'x'", "e.detail, 'x'", StringComparison.Ordinal);
        _bench.Files.Write("t.mjs", changed);
        string arguments = Edit("t.mjs", Hex(Seen), "  assert.equal(e.message, 'y');", "  assert.equal(e.detail, 'y');");

        ToolRun dryRun = await _bench.RunAsync("edit", arguments[..^1] + ",\"preview\":true}");
        ToolRun run = await _bench.RunAsync("edit", arguments[..^1] + $",\"previewedSha256\":\"{Hex(changed)}\"}}");

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (dryRun.Status, dryRun.Receipt.Effect));
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(changed)), dryRun.Receipt.Target!.Before);
        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed), (run.Status, run.Receipt.Effect));
        Assert.Equal(changed.Replace("e.message, 'y'", "e.detail, 'y'", StringComparison.Ordinal), Disk("t.mjs"));
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(changed)), run.Receipt.Target!.Before);
        Assert.Equal((EditData.Applied, Hex(Seen)), (run.Data<EditData>().Changed, run.Data<EditData>().Expected));
        Assert.Contains("had changed since this session last read or wrote it", run.Text, StringComparison.Ordinal);
        Assert.Equal(changed, Encoding.UTF8.GetString(run.Streams[ToolStreams.Before]));
    }

    /// <summary>
    /// Undo of an edit made on a state only the disk knew: the receipt names that state and carries its bytes as they were at the moment
    /// of the edit, and restore puts them back byte for byte, byte order mark and CRLF included.
    /// </summary>
    [Fact]
    public async Task The_before_image_of_an_edit_of_a_changed_file_is_the_unrecorded_state_and_restores_byte_for_byte()
    {
        byte[] seen = [0xEF, 0xBB, 0xBF, .. "one\r\ntwo\r\n"u8];
        byte[] unrecorded = [0xEF, 0xBB, 0xBF, .. "one\r\ntwo\r\nformatted \r\n"u8];
        _bench.Put("w.txt", unrecorded);
        string hex = ExpectedDigest.Hex(Sha256Digest.Compute(unrecorded));

        ToolRun run = await _bench.RunAsync("edit", Edit("w.txt", ExpectedDigest.Hex(Sha256Digest.Compute(seen)), "two", "2", $",\"previewedSha256\":\"{hex}\""));
        byte[] image = run.Streams[ToolStreams.Before];
        byte[] left = _bench.Bytes("w.txt");
        ToolRun restored = await _bench.RunAsync("restore", $$"""{"path":"w.txt","expectedSha256":"{{ExpectedDigest.Hex(Sha256Digest.Compute(left))}}","contentBase64":"{{Convert.ToBase64String(image)}}"}""");

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(Sha256Digest.Compute(unrecorded), run.Receipt.Target!.Before);
        Assert.Equal(unrecorded, image);
        Assert.Equal([0xEF, 0xBB, 0xBF, .. "one\r\n2\r\nformatted \r\n"u8], left);
        Assert.Equal(ToolStatus.Succeeded, restored.Status);
        Assert.Equal(unrecorded, _bench.Bytes("w.txt"));
    }

    /// <summary>The change that runs is the change the dry run showed: a file that changed again after it is refused, and stays as it is.</summary>
    [Fact]
    public async Task An_edit_of_a_changed_file_is_refused_unless_the_dry_run_found_it_in_the_same_state()
    {
        string changed = Seen + "// formatted\n";
        _bench.Files.Write("t.mjs", changed);
        string arguments = Edit("t.mjs", Hex(Seen), "test('two'", "test('2'");

        ToolRun unshown = await _bench.RunAsync("edit", arguments);
        ToolRun moved = await _bench.RunAsync("edit", arguments[..^1] + $",\"previewedSha256\":\"{Hex(Seen)}\"}}");

        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.Moved), (unshown.ErrorCode, unshown.Data<EditData>().Changed));
        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.Moved), (moved.ErrorCode, moved.Data<EditData>().Changed));
        Assert.Equal(changed, Disk("t.mjs"));
        Assert.Contains("Next: read t.mjs again", moved.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Returning_to_the_original_bytes_after_a_later_preview_does_not_authorise_a_different_edit()
    {
        const string Original = "service=rail\nstatus=pending\n";
        const string Later = "service=ferry\nstatus=pending\n";
        _bench.Files.Write("delivery.txt", Later);
        string arguments = Edit("delivery.txt", Hex(Original), "status=pending", "status=shipped");
        ToolRun preview = await _bench.RunAsync("edit", arguments[..^1] + ",\"preview\":true}");
        Assert.Equal(ToolStatus.Succeeded, preview.Status);
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(Later)), preview.Receipt.Target!.Before);

        _bench.Files.Write("delivery.txt", Original);
        ToolRun run = await _bench.RunAsync("edit", arguments[..^1] + $",\"previewedSha256\":\"{Hex(Later)}\"}}");

        Assert.Equal(Original, Disk("delivery.txt"));
        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EffectCertainty.None), (run.ErrorCode, run.Receipt.Effect));
        Assert.Equal(EditData.Moved, run.Data<EditData>().Changed);
        Assert.DoesNotContain(ToolStreams.Before, run.Streams.Keys, StringComparer.Ordinal);
    }

    /// <summary>What one old text occurring once does not show: every occurrence of a replaceAll, and an old text that is not there.</summary>
    [Fact]
    public async Task An_edit_of_a_changed_file_that_sets_replace_all_or_cannot_apply_is_refused_with_why_and_the_nearest_lines()
    {
        string changed = Seen.Replace("'x'", "'z'", StringComparison.Ordinal);
        _bench.Files.Write("t.mjs", changed);
        string previewed = $",\"previewedSha256\":\"{Hex(changed)}\"";

        ToolRun all = await _bench.RunAsync("edit", $$"""{"path":"t.mjs","expectedSha256":"{{Hex(Seen)}}","edits":[{"oldText":"e.message","newText":"e.detail","replaceAll":true}]{{previewed}}}""");
        ToolRun gone = await _bench.RunAsync("edit", Edit("t.mjs", Hex(Seen), "  assert.equal(e.message, 'x');", "  assert.equal(e.detail, 'x');", previewed));
        ToolRun twice = await _bench.RunAsync("edit", Edit("t.mjs", Hex(Seen), "assert.equal(e.message", "assert.equal(e.detail", previewed));

        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.ReplaceAll), (all.ErrorCode, all.Data<EditData>().Changed));
        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.Edits), (gone.ErrorCode, gone.Data<EditData>().Changed));
        Assert.Contains("     4\t  assert.equal(e.message, 'z');\n", gone.Text, StringComparison.Ordinal);
        Assert.Contains("what differs: line 4: the file has `z` where the old text has `x`", gone.Text, StringComparison.Ordinal);
        Assert.Contains("cannot apply: the old text occurs 2 times (from lines 4, 8)", twice.Text, StringComparison.Ordinal);
        Assert.Equal(changed, Disk("t.mjs"));
    }

    /// <summary>A call as the Kernel runs it: its dry run, then the change, told the state the dry run found when that is not the one expected.</summary>
    private async Task<ToolRun> AsTheKernelRunsAsync(string arguments)
    {
        ToolRun dryRun = await _bench.RunAsync("edit", arguments[..^1] + ",\"preview\":true}");
        if (dryRun.Status != ToolStatus.Succeeded)
        {
            return dryRun;
        }

        string seen = ExpectedDigest.Format(dryRun.Receipt.Target!.Before);
        return await _bench.RunAsync("edit", arguments.Contains(seen, StringComparison.Ordinal) ? arguments : arguments[..^1] + $",\"previewedSha256\":\"{seen}\"}}");
    }

    /// <summary>Two edits of one file in one answer, both recorded with the read's state: the first makes the text the second looks for.</summary>
    [Fact]
    public async Task Same_answer_edits_where_the_first_creates_the_text_the_second_looks_for_both_apply()
    {
        _bench.Files.Write("t.mjs", "a();\n");

        ToolRun first = await AsTheKernelRunsAsync(Edit("t.mjs", Hex("a();\n"), "a();", "a();\nb();"));
        ToolRun second = await AsTheKernelRunsAsync(Edit("t.mjs", Hex("a();\n"), "b();", "c();"));

        Assert.Equal((ToolStatus.Succeeded, ToolStatus.Succeeded), (first.Status, second.Status));
        Assert.Equal(EditData.Applied, second.Data<EditData>().Changed);
        Assert.Equal("a();\nc();\n", Disk("t.mjs"));
    }

    [Fact]
    public async Task Same_answer_edits_where_the_first_removes_the_text_the_second_looks_for_refuse_the_second_with_the_lines_as_they_stand()
    {
        _bench.Files.Write("t.mjs", "a();\nb();\n");

        ToolRun first = await AsTheKernelRunsAsync(Edit("t.mjs", Hex("a();\nb();\n"), "a();\nb();", "a();"));
        ToolRun second = await AsTheKernelRunsAsync(Edit("t.mjs", Hex("a();\nb();\n"), "b();", "c();"));

        Assert.Equal(ToolStatus.Succeeded, first.Status);
        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.Edits), (second.ErrorCode, second.Data<EditData>().Changed));
        Assert.Contains("edit 0: cannot apply: the old text does not occur in the file", second.Text, StringComparison.Ordinal);
        Assert.Contains("Next: read t.mjs again and check the intended location.", second.Text, StringComparison.Ordinal);
        Assert.Equal("a();\n", Disk("t.mjs"));
    }

    [Fact]
    public async Task Same_answer_edits_where_the_first_makes_the_text_occur_twice_refuse_the_second_naming_both_lines()
    {
        _bench.Files.Write("t.mjs", "a();\nb();\n");

        ToolRun first = await AsTheKernelRunsAsync(Edit("t.mjs", Hex("a();\nb();\n"), "a();", "b();"));
        ToolRun second = await AsTheKernelRunsAsync(Edit("t.mjs", Hex("a();\nb();\n"), "b();", "c();"));

        Assert.Equal(ToolStatus.Succeeded, first.Status);
        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.Edits), (second.ErrorCode, second.Data<EditData>().Changed));
        Assert.Contains("the old text occurs 2 times (from lines 1, 2)", second.Text, StringComparison.Ordinal);
        Assert.Equal("b();\nb();\n", Disk("t.mjs"));
    }

    /// <summary>
    /// Two answers' calls reach the tool host at once on one file, both after dry runs that saw the same state: one is made; the other is
    /// refused whole with the step that works, and is never made on a state its dry run did not see.
    /// </summary>
    [Fact]
    public async Task Two_edits_racing_on_one_file_make_one_change_and_refuse_the_other_cleanly()
    {
        const string Start = "a();\nb();\n";
        for (int round = 0; round < 20; round++)
        {
            _bench.Files.Write("r.mjs", Start);
            string left = Edit("r.mjs", Hex(Start), "a();", "A();");
            string right = Edit("r.mjs", Hex(Start), "b();", "B();");
            Assert.Equal(ToolStatus.Succeeded, (await _bench.RunAsync("edit", left[..^1] + ",\"preview\":true}")).Status);
            Assert.Equal(ToolStatus.Succeeded, (await _bench.RunAsync("edit", right[..^1] + ",\"preview\":true}")).Status);

            ToolRun[] runs = await Task.WhenAll(Task.Run(() => _bench.RunAsync("edit", left)), Task.Run(() => _bench.RunAsync("edit", right)));

            ToolRun won = Assert.Single(runs, static run => run.Status == ToolStatus.Succeeded);
            ToolRun lost = Assert.Single(runs, static run => run.Status != ToolStatus.Succeeded);
            Assert.Equal((ErrorCodes.PathCasMismatch.Value, EffectCertainty.None), (lost.ErrorCode, lost.Receipt.Effect));
            Assert.Contains("Next: read r.mjs again", lost.Text, StringComparison.Ordinal);
            Assert.Equal(ReferenceEquals(won, runs[0]) ? "A();\nb();\n" : "a();\nB();\n", Disk("r.mjs"));
        }
    }

    [Fact]
    public async Task An_edit_of_a_file_that_is_gone_says_so_and_does_not_send_the_model_to_read_it()
    {
        ToolRun run = await _bench.RunAsync("edit", Edit("t.mjs", Hex(Seen), "a", "b"));

        Assert.Equal((ErrorCodes.PathCasMismatch.Value, EditData.Missing), (run.ErrorCode, run.Data<EditData>().Changed));
        Assert.Contains("t.mjs does not exist", run.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("read t.mjs again", run.Text, StringComparison.Ordinal);
    }

    /// <summary>A write replaces the whole file, so one over a file that changed since the session saw it stays refused; it says what works.</summary>
    [Fact]
    public async Task A_write_over_a_file_changed_since_it_was_read_is_refused_and_told_to_read_it_again()
    {
        _bench.Files.Write("t.mjs", Seen + "// changed\n");

        ToolRun run = await _bench.RunAsync("write", $$"""{"path":"t.mjs","content":"x","expectedSha256":"{{Hex(Seen)}}"}""");

        Assert.Equal(ErrorCodes.PathCasMismatch.Value, run.ErrorCode);
        Assert.Equal(Seen + "// changed\n", Disk("t.mjs"));
        Assert.Contains("Next: read t.mjs again (any part of it), then send the write in a later answer with expectedSha256 left out", run.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// What read shows is what edit matches (the classic cause of "does not occur" on Windows): lines without their endings, after a byte
    /// order mark, with tabs and characters that are not ASCII as they are, and no sign of whether the last line has a line break.
    /// </summary>
    [Theory]
    [InlineData("\r\n", true)]
    [InlineData("\n", false)]
    public async Task Old_text_copied_from_what_read_showed_matches_the_file(string ending, bool bom)
    {
        string[] lines = ["first", "\tif (ü && ready) {", "\t\treturn \"naïve — ok\";", "\t}", "last line without a break"];
        byte[] content = [.. bom ? new byte[] { 0xEF, 0xBB, 0xBF } : [], .. Encoding.UTF8.GetBytes(string.Join(ending, lines))];
        _bench.Put("shown.cs", content);

        ToolRun read = await _bench.RunAsync("read", """{"path":"shown.cs"}""");
        string[] shown = [.. read.Data<ReadData>().Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(static line => line[(line.IndexOf('\t', StringComparison.Ordinal) + 1)..])];
        string oldText = string.Join('\n', shown[1..]) + "\n";
        ToolRun edit = await _bench.RunAsync("edit", Edit("shown.cs", read.Data<ReadData>().Sha256, oldText, "\tgone();\n"));

        Assert.Equal(lines, shown);
        Assert.Equal(ToolStatus.Succeeded, edit.Status);
        byte[] expected = [.. bom ? new byte[] { 0xEF, 0xBB, 0xBF } : [], .. Encoding.UTF8.GetBytes("first" + ending + "\tgone();")];
        Assert.Equal(expected, _bench.Bytes("shown.cs"));
    }

    /// <summary>A path given with another case or other slashes names the same file, for the state it is checked against and for the change.</summary>
    [Theory]
    [InlineData("SRC/T.MJS")]
    [InlineData("src\\\\t.mjs")]
    [InlineData("Src\\\\T.mjs")]
    public async Task A_path_with_another_case_or_other_slashes_edits_the_same_file(string spelled)
    {
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, "src"));
        _bench.Files.Write(Path.Combine("src", "t.mjs"), Seen);

        ToolRun run = await _bench.RunAsync("edit", Edit(spelled, Hex(Seen), "test('two'", "test('2'"));

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Contains("test('2'", Disk(Path.Combine("src", "t.mjs")), StringComparison.Ordinal);
    }
}
