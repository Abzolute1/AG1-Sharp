using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Testing;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Design spec AC-3.10: <c>grep</c> and <c>find</c> return what a reference implementation returns for the
/// thirty fixture queries over the sample workspace, and a pattern that backtracks without end stops at the
/// two-second match limit.
/// </summary>
public sealed class SearchTests : IDisposable
{
    private static readonly JsonElement Queries = LoadQueries();

    private readonly ToolBench _bench = new();

    public SearchTests()
    {
        CopyDirectory(RepositoryPaths.Fixture("workspaces", "p3-sample"), _bench.Files.Root);
    }

    public static TheoryData<string> GrepIds => [.. Queries.GetProperty("grep").EnumerateArray().Select(static query => query.GetProperty("id").GetString()!)];

    public static TheoryData<string> FindIds => [.. Queries.GetProperty("find").EnumerateArray().Select(static query => query.GetProperty("id").GetString()!)];

    public void Dispose() => _bench.Dispose();

    [Fact]
    public void The_fixture_holds_thirty_queries()
    {
        Assert.Equal(15, GrepIds.Count);
        Assert.Equal(15, FindIds.Count);
        Assert.Equal(30, GrepIds.Concat(FindIds).Select(static row => row.Data).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(GrepIds))]
    public async Task Grep_returns_what_the_reference_implementation_returns(string id)
    {
        JsonElement query = Query("grep", id);
        string pattern = query.GetProperty("pattern").GetString()!;
        string? path = Optional(query, "path");
        string? glob = Optional(query, "glob");
        bool ignoreCase = query.TryGetProperty("ignoreCase", out JsonElement flag) && flag.GetBoolean();
        List<(string File, int Line, string Text)> expected = SearchReference.Grep(_bench.Files.Root, pattern, path, glob, ignoreCase);

        ToolRun run = await _bench.RunAsync("grep", Arguments(query));

        GrepData data = run.Data<GrepData>();
        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(expected, data.Matches.Select(static match => (match.File, match.Line, match.Text)));
        Assert.Equal((false, 0), (data.Truncated, data.FilesSkipped));
        Assert.True(id is "g12" || expected.Count > 0, $"{id} matches nothing, so it proves nothing");
    }

    [Theory]
    [MemberData(nameof(FindIds))]
    public async Task Find_returns_what_the_reference_implementation_returns(string id)
    {
        JsonElement query = Query("find", id);
        List<string> expected = SearchReference.Find(_bench.Files.Root, query.GetProperty("glob").GetString()!, Optional(query, "path"));

        ToolRun run = await _bench.RunAsync("find", Arguments(query));

        FindData data = run.Data<FindData>();
        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(expected, data.Paths, StringComparer.Ordinal);
        Assert.False(data.Truncated);
        Assert.True(id is "f14" || expected.Count > 0, $"{id} finds nothing, so it proves nothing");
    }

    [Fact]
    public async Task A_pattern_that_backtracks_without_end_stops_at_the_two_second_match_limit()
    {
        _bench.Files.Write("trap.txt", new string('a', 64) + "!\n");
        long started = TimeProvider.System.GetTimestamp();

        ToolRun run = await _bench.RunAsync("grep", """{"pattern":"^(a+)+$","path":"trap.txt"}""");

        TimeSpan elapsed = TimeProvider.System.GetElapsedTime(started);
        Assert.Equal((ToolStatus.Failed, ErrorCodes.RegexTimedOut.Value, ErrorClass.Capacity), (run.Status, run.ErrorCode, run.Receipt.Error!.Class));
        Assert.InRange(elapsed, TimeSpan.FromSeconds(1.9), TimeSpan.FromSeconds(10));
        Assert.StartsWith("error: Capacity (AG1-TOL-013): ", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Searches_stop_at_their_limit_and_say_that_more_exists()
    {
        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"a","maxMatches":3}""");
        ToolRun find = await _bench.RunAsync("find", """{"glob":"*","maxResults":2}""");

        Assert.Equal((3, true), (grep.Data<GrepData>().Matches.Count, grep.Data<GrepData>().Truncated));
        Assert.Equal((2, true), (find.Data<FindData>().Paths.Count, find.Data<FindData>().Truncated));
        Assert.Contains("stopped at the match limit", grep.Text, StringComparison.Ordinal);
        Assert.Contains("more were not listed", find.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Searches_skip_files_that_are_not_text_never_enter_links_or_git_directories_and_cut_long_lines()
    {
        _bench.Put("blob.bin", [0x6E, 0x65, 0x65, 0x64, 0x6C, 0x65, 0x00, 0x01]);
        _bench.Files.Write(Path.Combine(".git", "config"), "needle in git\n");
        _bench.Files.Write("long.txt", "needle " + new string('x', 2_000) + "\n");
        _bench.PutOutside("secret.txt", "needle OUTSIDE\n");
        _bench.Files.Junction("link", _bench.Files.Outside);

        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle"}""");
        ToolRun find = await _bench.RunAsync("find", """{"glob":"**"}""");

        GrepData data = grep.Data<GrepData>();
        GrepMatch only = Assert.Single(data.Matches);
        Assert.Equal(("long.txt", 1, 400), (only.File, only.Line, only.Text.Length));
        Assert.Equal(1, data.FilesSkipped);
        Assert.DoesNotContain(find.Data<FindData>().Paths, static path => path.StartsWith(".git/", StringComparison.Ordinal) || path.StartsWith("link", StringComparison.Ordinal));
        Assert.Contains("blob.bin", find.Data<FindData>().Paths, StringComparer.Ordinal);
    }

    private static JsonElement LoadQueries()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(RepositoryPaths.Fixture("search", "p3-queries.json")));
        return document.RootElement.Clone();
    }

    private static JsonElement Query(string tool, string id) =>
        Queries.GetProperty(tool).EnumerateArray().Single(query => string.Equals(query.GetProperty("id").GetString(), id, StringComparison.Ordinal));

    private static string? Optional(JsonElement query, string name) => query.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;

    /// <summary>The query as tool arguments: everything but its id.</summary>
    private static string Arguments(JsonElement query) =>
        "{" + string.Join(',', query.EnumerateObject().Where(static member => !member.NameEquals("id")).Select(static member => $"\"{member.Name}\":{member.Value.GetRawText()}")) + "}";

    private static void CopyDirectory(string source, string destination)
    {
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
