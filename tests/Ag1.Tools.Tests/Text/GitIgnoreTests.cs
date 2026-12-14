using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Text;

/// <summary>Audit T6: the part of git's ignore rules that <c>grep</c> and <c>find</c> honour.</summary>
public sealed class GitIgnoreTests
{
    [Theory]
    [InlineData("bin", "bin", true, true)]
    [InlineData("bin", "src/app/bin", true, true)]
    [InlineData("bin", "src/app/bin", false, true)]
    [InlineData("bin/", "src/bin", true, true)]
    [InlineData("bin/", "src/bin", false, false)]
    [InlineData("*.log", "deep/down/trace.LOG", false, true)]
    [InlineData("*.log", "trace.log.txt", false, false)]
    [InlineData("/build", "build", true, true)]
    [InlineData("/build", "src/build", true, false)]
    [InlineData("doc/frotz", "doc/frotz", true, true)]
    [InlineData("doc/frotz", "a/doc/frotz", true, false)]
    [InlineData("**/foo", "a/b/foo", false, true)]
    [InlineData("**/foo/bar", "x/foo/bar", false, true)]
    [InlineData("abc/**", "abc/x/y", false, true)]
    [InlineData("abc/**", "abc", true, false)]
    [InlineData("a/**/b", "a/b", false, true)]
    [InlineData("a/**/b", "a/x/y/b", false, true)]
    [InlineData("[Dd]ebug/", "src/Debug", true, true)]
    [InlineData("[!a]x", "bx", false, true)]
    [InlineData("[!a]x", "ax", false, false)]
    [InlineData("file[0-9].txt", "file7.txt", false, true)]
    [InlineData("?.txt", "a.txt", false, true)]
    [InlineData("\\#hash", "#hash", false, true)]
    [InlineData("\\!bang", "!bang", false, true)]
    [InlineData("trail\\ ", "trail ", false, true)]
    [InlineData("spaces   ", "spaces", false, true)]
    public void One_pattern_matches_as_git_matches_it(string pattern, string path, bool isDirectory, bool ignored) =>
        Assert.Equal(ignored, GitIgnore.Ignores([GitIgnore.Parse(string.Empty, pattern)], path, isDirectory));

    [Fact]
    public void Comments_and_blank_lines_are_not_patterns()
    {
        GitIgnore file = GitIgnore.Parse(string.Empty, "# a comment\n\n   \r\n#bin\n");

        Assert.Null(file.Decide("bin", isDirectory: true));
        Assert.Null(file.Decide("# a comment", isDirectory: false));
    }

    [Fact]
    public void The_last_pattern_that_matches_decides_so_a_negation_takes_a_file_back()
    {
        GitIgnore file = GitIgnore.Parse(string.Empty, "*.log\n!keep.log\n");
        GitIgnore again = GitIgnore.Parse(string.Empty, "!keep.log\n*.log\n");

        Assert.Equal((true, false), (Ignored(file, "a.log"), Ignored(file, "logs/keep.log")));
        Assert.True(Ignored(again, "keep.log"));
    }

    [Fact]
    public void A_file_in_a_folder_speaks_only_of_what_is_below_it_and_anchors_there()
    {
        GitIgnore nested = GitIgnore.Parse("src/app", "/out\ncache/\n");

        Assert.True(Ignored(nested, "src/app/out", isDirectory: true));
        Assert.False(Ignored(nested, "src/app/lib/out", isDirectory: true));
        Assert.True(Ignored(nested, "src/app/lib/cache", isDirectory: true));
        Assert.Null(nested.Decide("out", isDirectory: true));
        Assert.Null(nested.Decide("src/application/out", isDirectory: true));
        Assert.True(Ignored(GitIgnore.Parse("SRC", "*.tmp"), "src/x.tmp"));
    }

    [Fact]
    public void The_deepest_file_that_speaks_decides()
    {
        GitIgnore root = GitIgnore.Parse(string.Empty, "*.gen.cs\n");
        GitIgnore below = GitIgnore.Parse("src", "!keep.gen.cs\n");

        Assert.False(GitIgnore.Ignores([below, root], "src/keep.gen.cs", isDirectory: false));
        Assert.True(GitIgnore.Ignores([below, root], "src/other.gen.cs", isDirectory: false));
        Assert.True(GitIgnore.Ignores([below, root], "keep.gen.cs", isDirectory: false));
        Assert.False(GitIgnore.Ignores([], "anything", isDirectory: false));
    }

    [Fact]
    public void A_file_gives_at_most_its_first_2000_patterns()
    {
        string text = string.Concat(Enumerable.Range(0, GitIgnore.MaxPatterns).Select(static n => $"f{n}\n")) + "late\n";
        GitIgnore file = GitIgnore.Parse(string.Empty, text);

        Assert.True(Ignored(file, $"f{GitIgnore.MaxPatterns - 1}"));
        Assert.False(Ignored(file, "late"));
    }

    private static bool Ignored(GitIgnore file, string path, bool isDirectory = false) => GitIgnore.Ignores([file], path, isDirectory);
}
