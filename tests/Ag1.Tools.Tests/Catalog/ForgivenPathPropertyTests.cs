using Ag1.Domain.Containment;
using Ag1.Tools.Catalog;
using FsCheck.Xunit;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// Audit T8: whatever text a model writes, forgiving it never yields a path outside the workspace root. A forgiven path
/// is the path unchanged, the root itself, or a relative path the textual rules accept, which names, below the root, the
/// file the absolute path named.
/// </summary>
public sealed class ForgivenPathPropertyTests
{
    private const string Replay = "(20261202,4111)";
    private const string Root = PathCase.Root;

    [Property(MaxTest = 20_000, Replay = Replay, Arbitrary = [typeof(PathCaseArbitrary)])]
    public void A_forgiven_path_never_leaves_the_root(PathCase c)
    {
        string text = c.Text;

        string? forgiven = ForgivenPaths.Forgive(text, c.Optional, Root);

        if (forgiven is null)
        {
            Assert.True(c.Optional, $"'{text}' became the root for a required path");
            return;
        }

        if (string.Equals(forgiven, text, StringComparison.Ordinal))
        {
            return;
        }

        Assert.True(WorkspacePath.TryParse(forgiven, out WorkspacePath? relative, out _), $"'{text}' became '{forgiven}', which the rules refuse");
        string full = Path.GetFullPath(Path.Combine(Root, relative.ToString()));
        Assert.StartsWith(Root + @"\", full, StringComparison.OrdinalIgnoreCase);
        if (Absolute(text) is { } meant)
        {
            Assert.Equal(meant, full, ignoreCase: true);
        }
    }

    [Theory]
    [InlineData(@"C:\work\app\src\a.cs", false, "src/a.cs")]
    [InlineData(@"c:\WORK\App\src\a.cs", false, "src/a.cs")]
    [InlineData("C:/work/app/src/a.cs", false, "src/a.cs")]
    [InlineData(@"\\?\C:\work\app\src", true, "src")]
    [InlineData("/c/work/app/src/a.cs", false, "src/a.cs")]
    [InlineData(@"C:\work\app\src\", true, "src")]
    [InlineData(@"C:\work\app", true, null)]
    [InlineData(@"C:\work\app\", true, null)]
    [InlineData(@"C:\work\app", false, @"C:\work\app")]
    [InlineData(@"C:\work\app2\a.cs", false, @"C:\work\app2\a.cs")]
    [InlineData(@"C:\work\app\..\secret.txt", false, @"C:\work\app\..\secret.txt")]
    [InlineData(@"C:\work\app\\a.cs", false, @"C:\work\app\\a.cs")]
    [InlineData(@"C:\work\app\a.cs:hidden", false, @"C:\work\app\a.cs:hidden")]
    [InlineData(@"C:\work\appsrc\a.cs", false, @"C:\work\appsrc\a.cs")]
    [InlineData(@"D:\work\app\a.cs", false, @"D:\work\app\a.cs")]
    [InlineData(@"C:work\app\a.cs", false, @"C:work\app\a.cs")]
    [InlineData(@"\work\app\a.cs", false, @"\work\app\a.cs")]
    [InlineData(@"\\server\share\work\app\a.cs", false, @"\\server\share\work\app\a.cs")]
    [InlineData("./src/a.cs", false, "src/a.cs")]
    [InlineData(@".\src\a.cs", false, @"src\a.cs")]
    public void An_absolute_path_below_the_root_becomes_the_path_below_it_and_nothing_else_does(string path, bool optional, string? expected) =>
        Assert.Equal(expected, ForgivenPaths.Forgive(path, optional, Root));

    [Fact]
    public void Without_the_root_no_absolute_path_is_forgiven() =>
        Assert.Equal(@"C:\work\app\src\a.cs", ForgivenPaths.Forgive(@"C:\work\app\src\a.cs", optional: false));

    /// <summary>The full path an absolute path in one of the forgiven forms names; null for any other text.</summary>
    private static string? Absolute(string text)
    {
        string normal = text.StartsWith(@"\\?\", StringComparison.Ordinal) ? text[4..]
            : text.Length >= 2 && text[0] == '/' && char.IsAsciiLetter(text[1]) && (text.Length == 2 || text[2] == '/') ? text[1] + ":" + text[2..]
            : text;
        return normal.Length >= 3 && char.IsAsciiLetter(normal[0]) && normal[1] == ':' && normal[2] is '\\' or '/'
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(normal.Replace('/', '\\')))
            : null;
    }
}
