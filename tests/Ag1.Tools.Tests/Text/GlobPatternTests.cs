using Ag1.Domain.Errors;
using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Text;

/// <summary>The file-name patterns of <c>find</c> and <c>grep</c> (design spec P3.4 contract 8).</summary>
public sealed class GlobPatternTests
{
    [Theory]
    [InlineData("*.cs", "Program.cs", true)]
    [InlineData("*.cs", "src/app/Program.CS", true)]
    [InlineData("*.cs", "src/app/Program.csproj", false)]
    [InlineData("Program.*", "src/Program.cs", true)]
    [InlineData("readme.md", "docs/README.md", true)]
    [InlineData("?.txt", "a.txt", true)]
    [InlineData("?.txt", "ab.txt", false)]
    [InlineData("*", "anything", true)]
    [InlineData("a*b*c", "aXXbYYc", true)]
    [InlineData("a*b*c", "aXXbYY", false)]
    [InlineData("*a", "banana", true)]
    [InlineData("**", "deep/down/file", true)]
    public void A_pattern_without_a_slash_is_tried_against_the_file_name_at_any_depth(string pattern, string path, bool expected) =>
        Assert.Equal(expected, GlobPattern.Parse(pattern).IsMatch(path));

    [Theory]
    [InlineData("src/*.cs", "src/a.cs", true)]
    [InlineData("src/*.cs", "src/sub/a.cs", false)]
    [InlineData("src/*.cs", "a.cs", false)]
    [InlineData("src/**/*.cs", "src/a.cs", true)]
    [InlineData("src/**/*.cs", "src/x/y/a.cs", true)]
    [InlineData("src/**/*.cs", "tests/x/a.cs", false)]
    [InlineData("**/bin/**", "a/bin/b/c.dll", true)]
    [InlineData("**/bin/**", "a/binary/c.dll", false)]
    [InlineData("docs/guide.md", "docs/guide.md", true)]
    [InlineData("docs/guide.md", "docs/guide.md/x", false)]
    [InlineData("src\\*.cs", "src/a.cs", true)]
    [InlineData("**/*.md", "readme.md", true)]
    public void A_pattern_with_a_slash_is_tried_against_the_whole_path(string pattern, string path, bool expected) =>
        Assert.Equal(expected, GlobPattern.Parse(pattern).IsMatch(path));

    [Theory]
    [InlineData("")]
    [InlineData("/rooted")]
    [InlineData("a//b")]
    [InlineData("a/")]
    [InlineData("../up")]
    [InlineData("a/./b")]
    [InlineData("C:/x")]
    public void A_pattern_that_is_empty_rooted_or_dotted_is_refused(string pattern)
    {
        ToolException error = Assert.Throws<ToolException>(() => GlobPattern.Parse(pattern));

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, error.Code);
    }

    [Theory]
    [InlineData("*.{cs,csproj}", "src/a.cs", true)]
    [InlineData("*.{cs,csproj}", "src/a.csproj", true)]
    [InlineData("*.{cs,csproj}", "src/a.md", false)]
    [InlineData("{src,tests}/**/*.cs", "tests/x/a.cs", true)]
    [InlineData("{src,tests}/**/*.cs", "docs/a.cs", false)]
    [InlineData("src/{app,lib}/*.{cs,py}", "src/lib/text_utils.py", true)]
    [InlineData("src/{app,lib}/*.{cs,py}", "src/other/a.cs", false)]
    [InlineData("{a,b{c,d}}.txt", "bd.txt", true)]
    [InlineData("{a,b{c,d}}.txt", "b.txt", false)]
    [InlineData("file{,.bak}", "file.bak", true)]
    [InlineData("file{,.bak}", "file", true)]
    [InlineData("{*.md,docs/*.txt}", "deep/readme.md", true)]
    [InlineData("{*.md,docs/*.txt}", "docs/a.txt", true)]
    [InlineData("{*.md,docs/*.txt}", "deep/docs/a.txt", false)]
    public void Braces_stand_for_each_of_their_alternatives(string pattern, string path, bool expected) =>
        Assert.Equal(expected, GlobPattern.Parse(pattern).IsMatch(path));

    [Theory]
    [InlineData("*.{cs")]
    [InlineData("*.cs}")]
    [InlineData("{}")]
    [InlineData("{a,../b}")]
    [InlineData("{a,b}{c,d}{e,f}{g,h}{i,j}{k,l}{m,n}")]
    public void Braces_that_do_not_close_name_nothing_or_expand_too_far_are_refused(string pattern)
    {
        ToolException error = Assert.Throws<ToolException>(() => GlobPattern.Parse(pattern));

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, error.Code);
        Assert.StartsWith("A glob is a relative pattern such as", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pattern_longer_than_1024_characters_is_refused() =>
        Assert.Throws<ToolException>(() => GlobPattern.Parse(new string('a', 1_025)));
}
