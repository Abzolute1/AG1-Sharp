using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Tools.Catalog;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// Design spec P3.4 contract 8, §7.10: what the model is shown for a receipt, within the tool's budget, and
/// what an approver is shown for a call, complete.
/// </summary>
public sealed class RenderTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();
    private static readonly Sha256Digest Result = Sha256Digest.Compute("result"u8);
    private static readonly Sha256Digest Before = Sha256Digest.Compute("before"u8);
    private static readonly Sha256Digest After = Sha256Digest.Compute("after"u8);
    private static readonly ToolHostEnvironment Environment = new(
        [ContainmentTier.ReadOnly, ContainmentTier.Write],
        [new InterpreterIdentity("powershell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Before, VolumeSerial: 1, FileId: "00000000000000000000000000000001", Size: 10)]);

    private static ToolReceipt Receipt<T>(string tool, T data, TargetChange? target = null, ToolFailure? error = null)
        where T : class =>
        new(tool, EffectCertainty.None, error, target, [], ToolJson.WriteData(data));

    [Fact]
    public void A_read_shows_the_digest_the_range_and_the_numbered_lines()
    {
        string hex = ExpectedDigest.Hex(Before);
        var some = new ReadData("src/app.cs", hex, 120, FirstLine: 1, LineCount: 2, TotalLines: 9, Truncated: false, NextOffset: 3, "     1\tone\n     2\ttwo\n");
        var all = some with { TotalLines = 2, NextOffset = null };

        Assert.Equal($"path: src/app.cs\nsha256: {hex}\nlines 1-2 of 9; more follow, continue with offset 3\n     1\tone\n     2\ttwo\n", Catalog.Render(Receipt("read", some), Result));
        Assert.Equal($"path: src/app.cs\nsha256: {hex}\nlines 1-2 of 2\n     1\tone\n     2\ttwo\n", Catalog.Render(Receipt("read", all), Result));
        Assert.EndsWith("lines 1-2 of 2; long lines were cut\n     1\tone\n     2\ttwo\n", Catalog.Render(Receipt("read", all with { Truncated = true }), Result), StringComparison.Ordinal);
        Assert.EndsWith("the file is empty\n", Catalog.Render(Receipt("read", all with { TotalLines = 0, LineCount = 0, FirstLine = 0, Text = string.Empty }), Result), StringComparison.Ordinal);
        Assert.EndsWith("no lines returned: the file has 2 lines\n", Catalog.Render(Receipt("read", all with { LineCount = 0, FirstLine = 0, Text = string.Empty }), Result), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_read_that_returned_lines_names_the_file_its_result_shows()
    {
        string hex = ExpectedDigest.Hex(Before);
        var lines = new ReadData("src/app.cs", hex, 120, FirstLine: 3, LineCount: 5, TotalLines: 9, Truncated: false, NextOffset: 8, "text");
        using JsonDocument other = JsonDocument.Parse("""{"unexpected":true}""");

        Assert.Equal(new ResultSource("src/app.cs", hex, 3, 7), Catalog.SourceOf(Receipt("read", lines)));
        Assert.Null(Catalog.SourceOf(Receipt("read", lines with { LineCount = 0, FirstLine = 0 })));
        Assert.Null(Catalog.SourceOf(Receipt("read", lines, error: new ToolFailure("AG1-PTH-005", ErrorClass.Validation, "not found"))));
        Assert.Null(Catalog.SourceOf(new ToolReceipt("read", EffectCertainty.None, null, null, [], other.RootElement.Clone())));
        Assert.Null(Catalog.SourceOf(Receipt("ls", new LsData("docs", [], Truncated: false))));
        Assert.Null(Catalog.SourceOf(new ToolReceipt("retired_tool", EffectCertainty.None, null, null, [], other.RootElement.Clone())));
    }

    [Fact]
    public void Listings_and_searches_are_one_entry_per_line_under_a_count()
    {
        var ls = new LsData("docs", [new LsEntry("guide", "dir", 0), new LsEntry("guide/intro.md", "file", 1_234), new LsEntry("latest", "link", 0)], Truncated: false);
        var grep = new GrepData([new GrepMatch("src/a.cs", 12, "    return x; // NOTE")], FilesSearched: 4, FilesSkipped: 1, Truncated: true);
        var find = new FindData(["docs/a.md", "readme.md"], Truncated: false);

        Assert.Equal("docs: 3 entries\ndir   guide/\nfile  guide/intro.md  1234\nlink  latest\n", Catalog.Render(Receipt("ls", ls), Result));
        Assert.StartsWith("(workspace root): 0 entries; more were not listed (list a subfolder, or use find with a pattern)\n", Catalog.Render(Receipt("ls", new LsData(string.Empty, [], Truncated: true)), Result), StringComparison.Ordinal);
        Assert.Equal(
            "1 matching line; 4 files searched; 1 skipped (not text or too large); stopped at the match limit (narrow the pattern, the glob or the path)\nsrc/a.cs:12:     return x; // NOTE\n",
            Catalog.Render(Receipt("grep", grep), Result));
        Assert.Equal("0 matching lines; 2 files searched\n", Catalog.Render(Receipt("grep", new GrepData([], 2, 0, Truncated: false)), Result));
        Assert.Equal("2 paths\ndocs/a.md\nreadme.md\n", Catalog.Render(Receipt("find", find), Result));
        Assert.Equal("0 paths; more were not listed (narrow the pattern or give a folder as path)\n", Catalog.Render(Receipt("find", new FindData([], Truncated: true)), Result));
    }

    [Fact]
    public void A_write_and_an_edit_show_the_digests_before_and_after()
    {
        var created = new WriteData(Preview: false, Created: true, Bytes: 12);
        var edited = new EditData(Preview: false, Bytes: 40, Replacements: 2, "--- a/a.txt\n+++ b/a.txt\n@@ -1,1 +1,1 @@\n-a\n+b\n", DiffTruncated: true, FailedEdit: -1, []);

        Assert.Equal(
            $"wrote new.txt: 12 bytes, new file\nbefore: absent\nafter: {ExpectedDigest.Hex(After)}\n",
            Catalog.Render(Receipt("write", created, new TargetChange("new.txt", null, After)), Result));
        Assert.StartsWith("would write a.txt: 12 bytes\n", Catalog.Render(Receipt("write", created with { Preview = true, Created = false }, new TargetChange("a.txt", Before, After)), Result), StringComparison.Ordinal);
        Assert.Equal(
            $"edited a.txt: 2 replacements, 40 bytes\nbefore: {ExpectedDigest.Hex(Before)}\nafter: {ExpectedDigest.Hex(After)}\n--- a/a.txt\n+++ b/a.txt\n@@ -1,1 +1,1 @@\n-a\n+b\n[the diff is cut here; the whole diff is stored with the result]\n",
            Catalog.Render(Receipt("edit", edited, new TargetChange("a.txt", Before, After)), Result));
        Assert.StartsWith("would edit a.txt", Catalog.Render(Receipt("edit", edited with { Preview = true }, new TargetChange("a.txt", Before, After)), Result), StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_shows_how_it_ended_the_size_and_digest_of_all_its_output_and_the_end_of_it()
    {
        string hex = ExpectedDigest.Hex(After);
        var done = new ShellData("powershell", ExitCode: 3, TimedOut: false, OutputLimit: false, OutputBytes: 6, hex, "hello\n");

        Assert.Equal($"exit code: 3\noutput: 6 bytes, sha256 {hex}\nhello\n", Catalog.Render(Receipt("shell", done), Result));
        Assert.Equal(
            $"the command ran into its time limit and was stopped\noutput: 900000 bytes, sha256 {hex}; only the end is shown\nhello\n",
            Catalog.Render(Receipt("shell", done with { ExitCode = null, TimedOut = true, OutputBytes = 900_000 }), Result));
        Assert.StartsWith("the command produced more output than one call may and was stopped\n", Catalog.Render(Receipt("shell", done with { ExitCode = null, OutputLimit = true }), Result), StringComparison.Ordinal);
        Assert.StartsWith("the command was stopped\n", Catalog.Render(Receipt("shell", done with { ExitCode = null }), Result), StringComparison.Ordinal);

        string longTail = string.Concat(Enumerable.Range(0, 4_000).Select(static n => $"line {n:D5}\n"));
        string shown = Catalog.Render(Receipt("shell", done with { OutputBytes = 44_000, Tail = longTail }), Result);
        Assert.True(Encoding.UTF8.GetByteCount(shown) <= 24 * 1024);
        Assert.StartsWith($"exit code: 3\noutput: 44000 bytes, sha256 {hex}; only the end is shown\n", shown, StringComparison.Ordinal);
        Assert.EndsWith("line 03998\nline 03999\n", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("[cut:", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_opens_with_its_class_and_code_and_adds_what_the_next_attempt_needs()
    {
        var conflict = new ToolFailure(ErrorCodes.PathCasMismatch.Value, ErrorClass.Conflict, "'a.txt' is not in the state the write expected; nothing was changed.");
        var noMatch = new ToolFailure(ErrorCodes.EditNoMatch.Value, ErrorClass.Validation, "Edit 0 cannot be applied: the old text does not occur in the file. Nothing was changed.");
        var advice = new EditData(Preview: true, 0, 0, string.Empty, DiffTruncated: false, FailedEdit: 0, [new EditCandidate(7, "{\n    return a - b;\n}")]);
        var timedOut = new ToolFailure(ErrorCodes.ToolTimedOut.Value, ErrorClass.Capacity, "The command ran longer than 1000 ms.");
        var output = new ShellData("cmd", null, TimedOut: true, OutputLimit: false, 3, ExpectedDigest.Hex(After), "ab\n");
        using JsonDocument empty = JsonDocument.Parse("{}");

        Assert.Equal(
            $"error: Conflict (AG1-PTH-008): 'a.txt' is not in the state the write expected; nothing was changed.\ncurrent sha256 of a.txt: {ExpectedDigest.Hex(Before)}\n"
            + "Next: read a.txt again (any part of it), then send the write in a later answer with expectedSha256 left out: the harness then expects the sha256 "
            + "that read returns. A sha256 written in the call is not used once this session has read or written the file.\n",
            Catalog.Render(new ToolReceipt("write", EffectCertainty.None, conflict, new TargetChange("a.txt", Before, null), [], empty.RootElement.Clone()), Result));
        Assert.EndsWith(
            "Next: a.txt does not exist now; to create it, send the write again with expectedSha256 \"absent\".\n",
            Catalog.Render(new ToolReceipt("write", EffectCertainty.None, conflict, new TargetChange("a.txt", null, null), [], empty.RootElement.Clone()), Result),
            StringComparison.Ordinal);
        Assert.Equal(
            "error: Validation (AG1-TOL-008): Edit 0 cannot be applied: the old text does not occur in the file. Nothing was changed.\n"
            + $"current sha256 of a.txt: {ExpectedDigest.Hex(Before)}\n"
            + "Places that equal the old text of edit 0 when whitespace is ignored — copy the text exactly as it stands there:\nline 7:\n{\n    return a - b;\n}\n",
            Catalog.Render(Receipt("edit", advice, new TargetChange("a.txt", Before, null), noMatch), Result));
        Assert.Equal(
            "error: Capacity (AG1-TOL-005): The command ran longer than 1000 ms.\nthe command ran into its time limit and was stopped\n"
            + $"output: 3 bytes, sha256 {ExpectedDigest.Hex(After)}\nab\n",
            Catalog.Render(Receipt("shell", output, error: timedOut), Result));
        Assert.Equal(
            "error: Validation (AG1-PTH-005): not found\nNext: use ls on its folder, or find to locate it, before trying again.\n",
            Catalog.Render(new ToolReceipt("read", EffectCertainty.None, new ToolFailure("AG1-PTH-005", ErrorClass.Validation, "not found"), null, [], empty.RootElement.Clone()), Result));
    }

    /// <summary>
    /// What the model reads of an edit refused for its old texts (2026-12-11): each edit would apply or cannot and why, the nearest
    /// lines as they stand and what differs, and that the call is sent again corrected; a single edit with nothing to add reads as before.
    /// </summary>
    [Fact]
    public void A_refused_edit_names_each_edit_and_shows_the_nearest_lines_of_one_that_cannot_apply()
    {
        var noMatch = new ToolFailure(ErrorCodes.EditNoMatch.Value, ErrorClass.Validation, "Edit 1 cannot be applied: the old text does not occur in the file. Nothing was changed.");
        var refused = new EditData(Preview: true, 0, 0, string.Empty, DiffTruncated: false, FailedEdit: 1, [])
        {
            Checks = [new EditCheck(0, 40), new EditCheck(1, 224, "the old text does not occur in the file", "   224\t  assert.equal(x, null);\n", "line 224: the file has `null` where the old text has `undefined`")],
        };
        var plain = new EditData(Preview: true, 0, 0, string.Empty, DiffTruncated: false, FailedEdit: 0, []) { Checks = [new EditCheck(0, 0, "the old text does not occur in the file")] };

        Assert.Equal(
            "error: Validation (AG1-TOL-008): Edit 1 cannot be applied: the old text does not occur in the file. Nothing was changed.\n"
            + $"current sha256 of t.mjs: {ExpectedDigest.Hex(Before)}\n"
            + "edit 0: would apply at line 40\n"
            + "edit 1: cannot apply: the old text does not occur in the file\n"
            + "  the lines of the file most like its old text, as they stand:\n   224\t  assert.equal(x, null);\n"
            + "  what differs: line 224: the file has `null` where the old text has `undefined`\n"
            + "Nothing was changed. Send the call again with the edits that cannot apply corrected; the others can stay as they are.\n",
            Catalog.Render(Receipt("edit", refused, new TargetChange("t.mjs", Before, null), noMatch), Result));
        Assert.Equal(
            "error: Validation (AG1-TOL-008): Edit 1 cannot be applied: the old text does not occur in the file. Nothing was changed.\n"
            + $"current sha256 of t.mjs: {ExpectedDigest.Hex(Before)}\n",
            Catalog.Render(Receipt("edit", plain, new TargetChange("t.mjs", Before, null), noMatch), Result));
    }

    /// <summary>
    /// What the model reads of an edit of a file that changed since the session last saw it (2026-12-11): made, with a note, when each
    /// old text occurs once; otherwise why not, and the one step that works.
    /// </summary>
    [Fact]
    public void An_edit_of_a_changed_file_says_what_was_done_and_the_step_that_works()
    {
        string expected = ExpectedDigest.Hex(After);
        var conflict = new ToolFailure(ErrorCodes.PathCasMismatch.Value, ErrorClass.Conflict, $"'t.mjs' is not in the state the call expects (expected {expected}, found {ExpectedDigest.Hex(Before)}); nothing was changed.");
        var made = new EditData(Preview: false, 10, 1, "--- a/t.mjs\n+++ b/t.mjs\n", DiffTruncated: false, -1, []) { Changed = EditData.Applied, Expected = expected };
        var all = new EditData(Preview: true, 0, 0, string.Empty, DiffTruncated: false, -1, []) { Changed = EditData.ReplaceAll, Expected = expected };
        var edits = all with { Changed = EditData.Edits, FailedEdit = 0, Checks = [new EditCheck(0, 3, "the old text occurs 2 times (from lines 3, 9); give more of the surrounding text or set replaceAll")] };
        var missing = all with { Changed = EditData.Missing };

        string applied = Catalog.Render(Receipt("edit", made, new TargetChange("t.mjs", Before, Result)), Result);
        string replaceAll = Catalog.Render(Receipt("edit", all, new TargetChange("t.mjs", Before, null), conflict), Result);
        string notEvery = Catalog.Render(Receipt("edit", edits, new TargetChange("t.mjs", Before, null), conflict), Result);
        string gone = Catalog.Render(Receipt("edit", missing, new TargetChange("t.mjs", null, null), conflict), Result);

        Assert.Contains("note: t.mjs had changed since this session last read or wrote it; the edit was made where each old text occurs once. Other parts of the file may differ from what you remember: read it again before relying on them.\n", applied, StringComparison.Ordinal);
        Assert.Contains("An edit that sets replaceAll is made only in the file as this session last saw it", replaceAll, StringComparison.Ordinal);
        Assert.EndsWith("Next: read t.mjs again (any part of it), then send the edit in a later answer; it then expects the sha256 that read returns.\n", replaceAll, StringComparison.Ordinal);
        Assert.Contains("or, only when it has neither read nor written the file, a sha256 written in the call)", replaceAll, StringComparison.Ordinal);
        Assert.Contains("here not every one does:\nedit 0: cannot apply: the old text occurs 2 times (from lines 3, 9)", notEvery, StringComparison.Ordinal);
        Assert.EndsWith("Next: send the call again with the edits that cannot apply corrected from the lines above, or read t.mjs again first.\n", notEvery, StringComparison.Ordinal);
        Assert.Contains("t.mjs does not exist", gone, StringComparison.Ordinal);
        Assert.DoesNotContain("read t.mjs again", gone, StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_refused_before_it_started_is_told_once_in_its_error_line()
    {
        const string why = "This command needs the network, which the sandbox does not have, so it was not started and cannot run here.";
        string empty = ExpectedDigest.Hex(Sha256Digest.Compute([]));
        var failure = new ToolFailure(ErrorCodes.ToolHostFailed.Value, ErrorCodes.ToolHostFailed.Class, why);
        var shell = new ShellData("powershell", ExitCode: null, TimedOut: false, OutputLimit: false, OutputBytes: 0, empty, string.Empty, Note: why, Blocked: "network");
        var job = new JobData("start", "job_01", "blocked", Pid: null, ExitCode: null, OutputBytes: 0, Tail: why);

        Assert.Equal($"error: External (AG1-TOL-003): {why}\n", Catalog.Render(Receipt("shell", shell, error: failure), Result));
        Assert.Equal($"error: External (AG1-TOL-003): {why}\njob job_01: not started\n", Catalog.Render(Receipt("job", job, error: failure), Result));

        // A command that ran and that the sandbox stopped still shows how it ended and its output.
        string ran = Catalog.Render(Receipt("shell", shell with { ExitCode = 1, OutputBytes = 3, Tail = "ab\n" }, error: failure), Result);
        Assert.Contains("exit code: 1\n", ran, StringComparison.Ordinal);
    }

    [Fact]
    public void A_result_larger_than_the_tools_budget_is_cut_and_names_where_the_whole_is_stored()
    {
        var huge = new FindData([.. Enumerable.Range(0, 3_000).Select(static n => $"some/long/directory/name/file-{n:D5}.txt")], Truncated: false);

        string text = Catalog.Render(Receipt("find", huge), Result);

        Assert.True(Encoding.UTF8.GetByteCount(text) <= 24 * 1024);
        Assert.StartsWith("3000 paths\nsome/long/directory/name/file-00000.txt\n", text, StringComparison.Ordinal);
        Assert.EndsWith($"bytes do not fit the result budget of 24576; the whole result is stored as artifact {Result}]", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_download_is_shown_on_three_lines_with_real_line_breaks()
    {
        var data = new WebDownloadData("https://example.com/a.png", "https://cdn.example.com/a.png", "assets/a.png", 1_234, "image/png", []);

        Assert.Equal(
            $"Downloaded image/png to assets/a.png: 1234 bytes\nsource: https://cdn.example.com/a.png\nafter: {ExpectedDigest.Format(After)}\n",
            Catalog.Render(Receipt("web_download", data, new TargetChange("assets/a.png", null, After)), Result));
    }

    [Fact]
    public void A_receipt_whose_data_is_not_the_tools_own_or_whose_tool_is_gone_is_shown_as_recorded()
    {
        using JsonDocument other = JsonDocument.Parse("""{"unexpected":true}""");

        Assert.Equal("""{"unexpected":true}""", Catalog.Render(new ToolReceipt("read", EffectCertainty.None, null, null, [], other.RootElement.Clone()), Result));
        Assert.Equal("""{"unexpected":true}""", Catalog.Render(new ToolReceipt("retired_tool", EffectCertainty.None, null, null, [], other.RootElement.Clone()), Result));
        Assert.Equal(
            "error: External (AG1-TOL-003): gone\n",
            Catalog.Render(new ToolReceipt("retired_tool", EffectCertainty.None, new ToolFailure("AG1-TOL-003", ErrorClass.External, "gone"), null, [], other.RootElement.Clone()), Result));
    }

    [Fact]
    public void A_command_is_described_with_its_interpreter_and_its_whole_command_line()
    {
        Assert.True(Catalog.TryPrepare("shell", Json("""{"command":"Remove-Item \"a b.txt\"","cwd":"src","timeoutMs":5000}"""), out PreparedToolCall? call, out _));
        Assert.True(Catalog.TryPrepare("shell", Json("""{"command":"dir","shell":"cmd"}"""), out PreparedToolCall? cmd, out _));

        IReadOnlyList<ApprovalField> fields = Catalog.Describe(call, Environment, preview: null);
        IReadOnlyList<ApprovalField> missing = Catalog.Describe(cmd, Environment, preview: null);

        Assert.Equal(
            [
                new ApprovalField("Command", "Remove-Item \"a b.txt\""),
                new ApprovalField("Shell", "powershell"),
                new ApprovalField("Interpreter", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe (sha256 " + ExpectedDigest.Hex(Before) + ")", Detail: true),
                new ApprovalField(
                    "Command line",
                    "\"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \""
                    + "Import-Module ($PSHOME+'\\Modules\\Microsoft.PowerShell.Management'),($PSHOME+'\\Modules\\Microsoft.PowerShell.Utility') -ErrorAction Stop;"
                    + "$null=New-PSDrive -Name ws -PSProvider FileSystem -Root ([Environment]::CurrentDirectory);Set-Location -LiteralPath 'ws:\\src';"
                    + "[Console]::OutputEncoding=New-Object Text.UTF8Encoding $false;$PSDefaultParameterValues['Out-File:Encoding']='utf8';Remove-Item \\\"a b.txt\\\"\"",
                    Detail: true),
                new ApprovalField("Working directory", "src"),
                new ApprovalField("Time limit", "5000 ms"),
            ],
            fields);
        Assert.Equal(["dir", "cmd", "(not available)", "(not available)", "(workspace root)", "120000 ms"], missing.Select(static field => field.Value), StringComparer.Ordinal);

        // C41: what the Host pinned and derives is a detail; what the model gave is not.
        Assert.Equal([false, false, true, true, false, false], missing.Select(static field => field.Detail));
    }

    [Fact]
    public void A_file_change_is_described_by_its_path_and_its_whole_diff_or_failing_that_its_whole_content()
    {
        string hex = ExpectedDigest.Hex(Before);
        Assert.True(Catalog.TryPrepare("write", Json("""{"path":"a.txt","content":"new content\n","expectedSha256":"absent"}"""), out PreparedToolCall? write, out _));
        Assert.True(Catalog.TryPrepare("edit", Json("{\"path\":\"a.txt\",\"expectedSha256\":\"" + hex + "\",\"edits\":[{\"oldText\":\"a\",\"newText\":\"b\"},{\"oldText\":\"c\",\"newText\":\"d\",\"replaceAll\":true}]}"), out PreparedToolCall? edit, out _));
        string diff = string.Concat(Enumerable.Repeat("+line\n", 40_000));

        Assert.Equal(
            [new ApprovalField("Path", "a.txt"), new ApprovalField("Expected state", "absent"), new ApprovalField("Diff", diff)],
            Catalog.Describe(write, Environment, diff));
        Assert.Equal(
            [new ApprovalField("Path", "a.txt"), new ApprovalField("Expected state", "absent"), new ApprovalField("Content", "new content\n")],
            Catalog.Describe(write, Environment, preview: null));
        Assert.Equal([new ApprovalField("Path", "a.txt"), new ApprovalField("Expected state", hex), new ApprovalField("Diff", diff)], Catalog.Describe(edit, Environment, diff));
        Assert.Equal(
            ["Path", "Expected state", "Edit 0: replace", "Edit 0: with", "Edit 1: replace, every occurrence", "Edit 1: with"],
            Catalog.Describe(edit, Environment, preview: null).Select(static field => field.Label),
            StringComparer.Ordinal);
    }

    [Fact]
    public void Every_other_tool_is_described_by_each_of_its_arguments()
    {
        Assert.True(Catalog.TryPrepare("grep", Json("""{"pattern":"NOTE","ignoreCase":true,"maxMatches":5}"""), out PreparedToolCall? grep, out _));

        Assert.Equal(
            [new ApprovalField("ignoreCase", "true"), new ApprovalField("maxMatches", "5"), new ApprovalField("pattern", "NOTE")],
            Catalog.Describe(grep, Environment, preview: null));
        Assert.Equal(ErrorCodes.ToolUnknown, Assert.Throws<ToolException>(() => Catalog.Describe(grep with { Entry = grep.Entry with { Name = "gone" } }, Environment, null)).Code);
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
