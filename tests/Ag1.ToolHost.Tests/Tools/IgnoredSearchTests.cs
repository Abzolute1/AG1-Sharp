using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Audit T6 and T12: <c>grep</c> and <c>find</c> leave out what the ignore rules leave out unless the call says otherwise
/// and say what they left out; <c>grep</c> shows context lines, lists files or counts lines, and takes brace globs.
/// </summary>
public sealed class IgnoredSearchTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public IgnoredSearchTests()
    {
        // The built-in names are ignored by position (audit G1): bin and obj beside a project file, node_modules beside package.json.
        _bench.Files.Write("src/app.csproj", "<Project />\n");
        _bench.Files.Write("web/package.json", "{}\n");
        _bench.Files.Write("src/app.cs", "needle in source\n");
        _bench.Files.Write("src/bin/Debug/app.xml", "needle in build output\n");
        _bench.Files.Write("src/obj/project.assets.json", "needle in restore output\n");
        _bench.Files.Write("web/node_modules/lib/index.js", "needle in a package\n");
        _bench.Files.Write("notes.md", "needle in notes\n");
    }

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Build_output_and_packages_are_not_searched_by_default_and_the_result_says_how_to_search_them()
    {
        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle"}""");
        ToolRun find = await _bench.RunAsync("find", """{"glob":"*"}""");

        Assert.Equal(["notes.md", "src/app.cs"], grep.Data<GrepData>().Matches.Select(static match => match.File), StringComparer.Ordinal);
        Assert.Equal(["notes.md", "src/app.cs", "src/app.csproj", "web/package.json"], find.Data<FindData>().Paths);
        SearchCoverage coverage = grep.Data<GrepData>().Coverage!;
        Assert.Equal(3, coverage.Ignored);
        Assert.Equal(["src/bin/", "src/obj/", "web/node_modules/"], coverage.IgnoredExamples, StringComparer.Ordinal);
        Assert.Contains("ignored: 3 folders and files left out by .gitignore, .ag1s/ignore and the built-in names (src/bin/, src/obj/, web/node_modules/); set includeIgnored to search them\n", grep.Text, StringComparison.Ordinal);
        Assert.Contains("set includeIgnored to search them", find.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncludeIgnored_searches_everything_but_dot_git()
    {
        _bench.Files.Write(".git/config", "needle in git\n");

        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle","includeIgnored":true}""");
        ToolRun find = await _bench.RunAsync("find", """{"glob":"*","includeIgnored":true}""");

        Assert.Equal(5, grep.Data<GrepData>().Matches.Count);
        Assert.Null(grep.Data<GrepData>().Coverage);
        Assert.Equal(7, find.Data<FindData>().Paths.Count);
        Assert.DoesNotContain(find.Data<FindData>().Paths, static path => path.StartsWith(".git/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_path_inside_an_ignored_folder_is_searched_when_named()
    {
        ToolRun folder = await _bench.RunAsync("grep", """{"pattern":"needle","path":"src/bin"}""");
        ToolRun file = await _bench.RunAsync("grep", """{"pattern":"needle","path":"src/obj/project.assets.json"}""");

        Assert.Equal(["src/bin/Debug/app.xml"], folder.Data<GrepData>().Matches.Select(static match => match.File), StringComparer.Ordinal);
        Assert.Equal(["src/obj/project.assets.json"], file.Data<GrepData>().Matches.Select(static match => match.File), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Nested_gitignore_files_negation_and_directory_only_patterns_apply()
    {
        _bench.Files.Write(".gitignore", "*.log\n!keep.log\ngenerated/\n/top.txt\n");
        _bench.Files.Write("src/.gitignore", "*.tmp\n!important.log\n");
        _bench.Files.Write("a.log", "needle\n");
        _bench.Files.Write("keep.log", "needle\n");
        _bench.Files.Write("src/important.log", "needle\n");
        _bench.Files.Write("src/other.log", "needle\n");
        _bench.Files.Write("src/x.tmp", "needle\n");
        _bench.Files.Write("x.tmp", "needle\n");
        _bench.Files.Write("generated/g.cs", "needle\n");
        _bench.Files.Write("src/generated", "needle: a file, which generated/ does not name\n");
        _bench.Files.Write("top.txt", "needle\n");
        _bench.Files.Write("src/top.txt", "needle\n");

        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle","output":"files"}""");
        ToolRun below = await _bench.RunAsync("grep", """{"pattern":"needle","path":"src","output":"files"}""");

        string[] expected = ["keep.log", "notes.md", "src/app.cs", "src/generated", "src/important.log", "src/top.txt", "x.tmp"];
        Assert.Equal(expected, grep.Data<GrepData>().Files!.Select(static file => file.File), StringComparer.Ordinal);
        // A search that starts below the root still applies the root's .gitignore.
        Assert.Equal(expected.Where(static path => path.StartsWith("src/", StringComparison.Ordinal)), below.Data<GrepData>().Files!.Select(static file => file.File), StringComparer.Ordinal);
    }

    [Fact]
    public async Task An_ignore_file_that_cannot_be_used_leaves_the_other_rules_in_force_and_is_noted()
    {
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, ".ag1s"));
        _bench.Put(".ag1s/ignore", [0x66, 0xFF, 0x0A]);

        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle"}""");

        Assert.Equal(ToolStatus.Succeeded, grep.Status);
        Assert.Equal(["notes.md", "src/app.cs"], grep.Data<GrepData>().Matches.Select(static match => match.File), StringComparer.Ordinal);
        Assert.Contains("note: .ag1s/ignore is not valid and was not applied", grep.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Context_lines_come_before_and_after_each_match_once_each()
    {
        _bench.Files.Write("ctx.txt", "1\n2\nhit 3\n4\n5\nhit 6\n7\n8\n9\n10\nhit 11\n");

        ToolRun run = await _bench.RunAsync("grep", """{"pattern":"hit","path":"ctx.txt","context":2}""");

        GrepData data = run.Data<GrepData>();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11], data.Matches.Select(static match => match.Line));
        Assert.Equal([3, 6, 11], data.Matches.Where(static match => !match.IsContext).Select(static match => match.Line));
        Assert.StartsWith("3 matching lines; 1 files searched\nctx.txt-1- 1\nctx.txt-2- 2\nctx.txt:3: hit 3\n", run.Text, StringComparison.Ordinal);

        ToolRun gap = await _bench.RunAsync("grep", """{"pattern":"hit 3|hit 11","path":"ctx.txt","context":1}""");
        Assert.Equal("2 matching lines; 1 files searched\nctx.txt-2- 2\nctx.txt:3: hit 3\nctx.txt-4- 4\n--\nctx.txt-10- 10\nctx.txt:11: hit 11\n", gap.Text);
    }

    [Fact]
    public async Task The_match_limit_counts_matches_not_context_lines()
    {
        _bench.Files.Write("ctx.txt", "a\nhit\nb\nhit\nc\n");

        ToolRun run = await _bench.RunAsync("grep", """{"pattern":"hit","path":"ctx.txt","context":1,"maxMatches":1}""");

        GrepData data = run.Data<GrepData>();
        Assert.Equal([1, 2, 3], data.Matches.Select(static match => match.Line));
        Assert.True(data.Truncated);
    }

    [Fact]
    public async Task Output_count_gives_each_files_matching_lines_and_files_stops_at_the_limit()
    {
        _bench.Files.Write("a.txt", "needle\nneedle\nhay\n");
        _bench.Files.Write("b.txt", "needle\n");

        ToolRun count = await _bench.RunAsync("grep", """{"pattern":"needle","glob":"*.{txt,md}","output":"count"}""");
        ToolRun files = await _bench.RunAsync("grep", """{"pattern":"needle","output":"files","maxMatches":2}""");

        Assert.Equal([new GrepFile("a.txt", 2), new GrepFile("b.txt", 1), new GrepFile("notes.md", 1)], count.Data<GrepData>().Files);
        Assert.StartsWith("3 matching files; 3 files searched\n", count.Text, StringComparison.Ordinal);
        Assert.EndsWith("a.txt:2\nb.txt:1\nnotes.md:1\n", count.Text, StringComparison.Ordinal);
        Assert.Empty(count.Data<GrepData>().Matches);
        Assert.Equal(["a.txt", "b.txt"], files.Data<GrepData>().Files!.Select(static file => file.File), StringComparer.Ordinal);
        Assert.True(files.Data<GrepData>().Truncated);
    }

    [Fact]
    public async Task Find_takes_a_brace_glob()
    {
        _bench.Files.Write("src/app.csproj", "<Project />\n");

        ToolRun find = await _bench.RunAsync("find", """{"glob":"src/*.{cs,csproj}"}""");

        Assert.Equal(["src/app.cs", "src/app.csproj"], find.Data<FindData>().Paths);
    }
}
