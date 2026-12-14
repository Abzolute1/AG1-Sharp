using Ag1.Domain.Tools;

namespace Ag1.Domain.Tests.Tools;

/// <summary>
/// The globs of the manifest (design spec P4.4 contracts 8 and 9; plan revision 39, V5): <c>**</c> alone for any
/// number of whole directories, none included; <c>*</c> for any run of characters other than <c>/</c>; names compared
/// without case.
/// </summary>
public sealed class PathGlobTests
{
    [Theory]
    [InlineData("**/*Tests.csproj", "App.Tests.csproj", true)]
    [InlineData("**/*Tests.csproj", "tests/App.Tests/App.Tests.csproj", true)]
    [InlineData("**/*Tests.csproj", "tests/App.Tests/App.csproj", false)]
    [InlineData("**/*Test*/**", "tests/App.Tests/UnitTest1.cs", true)]
    [InlineData("**/*Test*/**", "tests/App.Tests/sub/deep.cs", true)]
    [InlineData("**/*Test*/**", "src/Tests.cs", false)]
    [InlineData("**/__tests__/**", "web/__tests__/a.js", true)]
    [InlineData("**/__tests__/**", "__tests__/a.js", true)]
    [InlineData("**/*.test.*", "web/src/b.test.ts", true)]
    [InlineData("**/*.test.*", "web/src/b.ts", false)]
    [InlineData("package.json", "package.json", true)]
    [InlineData("package.json", "web/package.json", false)]
    [InlineData("PACKAGE.JSON", "package.json", true)]
    [InlineData("src/*.cs", "src/a.cs", true)]
    [InlineData("src/*.cs", "src/deep/a.cs", false)]
    [InlineData("src/**/*.cs", "src/a.cs", true)]
    [InlineData("src/**/*.cs", "src/x/y/a.cs", true)]
    [InlineData("*", "a", true)]
    [InlineData("*", "a/b", false)]
    [InlineData("a*b*c", "aXXbYYc", true)]
    [InlineData("a*b*c", "aXXbYY", false)]
    public void A_glob_matches_the_paths_its_wildcards_allow(string glob, string path, bool matches)
    {
        Assert.True(PathGlob.TryParse(glob, out PathGlob? parsed, out _));
        Assert.Equal(matches, parsed!.Matches(path));
    }

    [Theory]
    [InlineData("**", "a glob names more than **")]
    [InlineData("**/**", "a glob names more than **")]
    [InlineData("a**", "** stands alone between slashes")]
    [InlineData("src//a", "a glob has no empty segment")]
    [InlineData("/a", "a glob has no empty segment")]
    [InlineData("a/", "a glob has no empty segment")]
    [InlineData("", "a glob is 1 to 260 characters")]
    public void A_glob_that_is_not_one_says_why(string glob, string problem)
    {
        Assert.False(PathGlob.TryParse(glob, out _, out string? why));
        Assert.StartsWith(problem, why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_glob_is_at_most_260_characters()
    {
        Assert.True(PathGlob.TryParse(new string('a', 260), out _, out _));
        Assert.False(PathGlob.TryParse(new string('a', 261), out _, out _));
    }
}
