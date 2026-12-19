using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Tools.Catalog;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// Audit T6, T7, T12, T15: what the model is shown of context lines, file lists and counts, of what a search left out,
/// of a folder cut at its entry limit, and of a file's encoding.
/// </summary>
public sealed class SearchRenderTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();
    private static readonly Sha256Digest Result = Sha256Digest.Compute("result"u8);
    private static readonly Sha256Digest Before = Sha256Digest.Compute("before"u8);
    private static readonly Sha256Digest After = Sha256Digest.Compute("after"u8);

    [Fact]
    public void Reaching_the_size_limit_before_the_first_result_is_not_a_miss()
    {
        var partial = new GrepData([], 1, 0, Truncated: true)
        {
            FirstOmittedFile = "report.csv",
            FirstOmittedLine = 42,
            SizeLimited = true,
        };
        Assert.Null(Catalog.LevelOf(Receipt("grep", partial)));
        Assert.Contains("First omitted match at report.csv:42. Results for this file are incomplete.", Render("grep", partial), StringComparison.Ordinal);
        Assert.Equal("0 matching lines; 1 file searched\n", Render("grep", partial with { Truncated = false }));
    }

    [Fact]
    public void Context_lines_are_marked_with_dashes_and_gaps_with_a_separator_line()
    {
        var grep = new GrepData(
            [
                new GrepMatch("a.cs", 1, "one", IsContext: true),
                new GrepMatch("a.cs", 2, "TWO"),
                new GrepMatch("a.cs", 3, "three", IsContext: true),
                new GrepMatch("a.cs", 9, "NINE"),
                new GrepMatch("b.cs", 10, "TEN"),
            ],
            FilesSearched: 2,
            FilesSkipped: 0,
            Truncated: false);

        Assert.Equal(
            "3 matching lines; 2 files searched\na.cs-1- one\na.cs:2: TWO\na.cs-3- three\n--\na.cs:9: NINE\n--\nb.cs:10: TEN\n",
            Render("grep", grep));
    }

    [Fact]
    public void The_outputs_files_and_count_list_one_file_per_line()
    {
        var files = new GrepData([], 5, 0, Truncated: true, GrepData.FilesOutput, [new GrepFile("a.cs", 0), new GrepFile("b.cs", 0)]);
        var counts = new GrepData([], 5, 0, Truncated: false, GrepData.CountOutput, [new GrepFile("a.cs", 3)]);
        var none = new GrepData([], 5, 0, Truncated: false, GrepData.CountOutput, []);

        Assert.Equal("2 matching files; 5 files searched; stopped at the file limit (narrow the pattern, the glob or the path)\na.cs\nb.cs\n", Render("grep", files));
        Assert.Equal("1 matching file; 5 files searched\na.cs:3\n", Render("grep", counts));
        Assert.Equal(new ToolLevel("notice", "No line matched."), Catalog.LevelOf(Receipt("grep", none)));
        Assert.Null(Catalog.LevelOf(Receipt("grep", counts)));
    }

    [Fact]
    public void What_a_search_left_out_is_said_with_what_to_do_about_it()
    {
        var coverage = new SearchCoverage(7, ["bin/", "obj/", "node_modules/", "a.log", "x/"], ["only the first 10000 entries of big were searched: give a path below them"]);

        string grep = Render("grep", new GrepData([], 3, 0, Truncated: false, Coverage: coverage));
        string find = Render("find", new FindData(["a.cs"], Truncated: false, coverage));

        Assert.Equal(
            "0 matching lines; 3 files searched\n"
            + "ignored: 7 folders and files left out by .gitignore, .ag1s/ignore and the built-in names (bin/, obj/, node_modules/, a.log, x/, ...); set includeIgnored to search them\n"
            + "note: only the first 10000 entries of big were searched: give a path below them\n",
            grep);
        Assert.StartsWith("1 paths\nignored: 7 folders and files", find, StringComparison.Ordinal);
        Assert.EndsWith("give a path below them\na.cs\n", find, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_cut_at_its_entry_limit_is_named()
    {
        string text = Render("ls", new LsData("big", [new LsEntry("a", "file", 1)], Truncated: true, ["big"]));

        Assert.Equal("big: 1 entries; more were not listed (list a subfolder, or use find with a pattern)\nmore than 10000 entries, only the first 10000 read: big\nfile  a  1\n", text);
    }

    [Fact]
    public void A_read_names_an_encoding_other_than_plain_UTF_8()
    {
        string hex = ExpectedDigest.Hex(Before);
        var read = new ReadData("a.txt", hex, 10, 1, 1, 1, Truncated: false, NextOffset: null, "     1\tx\n", TextEncoding.Utf16LittleEndian.Name);

        Assert.Equal($"path: a.txt\nsha256: {hex}\nencoding: utf-16le with BOM; write and edit keep it\nlines 1-1 of 1\n     1\tx\n", Render("read", read));
        Assert.DoesNotContain("encoding", Render("read", read with { Encoding = "utf-8" }), StringComparison.Ordinal);
        Assert.DoesNotContain("encoding", Render("read", read with { Encoding = null }), StringComparison.Ordinal);
        Assert.Contains("encoding: not UTF-8 (perhaps a legacy code page); bytes that are not UTF-8 are shown as U+FFFD, and edit cannot change the file\n", Render("read", read with { Encoding = ReadData.NotUtf8 }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_write_says_what_it_kept_of_the_file()
    {
        var target = new TargetChange("a.txt", Before, After);

        Assert.StartsWith("wrote a.txt: 12 bytes, utf-16le with BOM kept, CRLF line endings kept\n", Render("write", new WriteData(false, false, 12, TextEncoding.Utf16LittleEndian.Name, WindowsLineEndings: true), target), StringComparison.Ordinal);
        Assert.StartsWith("wrote a.txt: 12 bytes, now UTF-8 (it was not UTF-8 or UTF-16 text)\n", Render("write", new WriteData(false, false, 12, Reencoded: true), target), StringComparison.Ordinal);
        Assert.StartsWith("wrote a.txt: 12 bytes\n", Render("write", new WriteData(false, false, 12), target), StringComparison.Ordinal);
    }

    private static string Render<T>(string tool, T data, TargetChange? target = null)
        where T : class => Catalog.Render(Receipt(tool, data, target), Result);

    private static ToolReceipt Receipt<T>(string tool, T data, TargetChange? target = null)
        where T : class =>
        new(tool, EffectCertainty.None, null, target, [], ToolJson.WriteData(data));
}
