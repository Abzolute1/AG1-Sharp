using Ag1.Domain.Errors;
using Ag1.Tools.Arguments;
using Ag1.Tools.Git;

namespace Ag1.Tools.Tests.Git;

/// <summary>
/// <c>repo</c>'s argument vector (design spec P4.4 contract 17; plan revision 49, E1, E3): git's options that turn
/// off hooks, the file system monitor, the pager, external diffs, the network, text conversion and signature checks
/// come first; the path comes after <c>--</c>; a revision is a hex name, <c>HEAD</c> or <c>HEAD~n</c>.
/// </summary>
public sealed class GitCommandTests
{
    private static readonly string[] Global =
    [
        "--no-optional-locks", "--no-pager", "--literal-pathspecs",
        "-c", "core.hooksPath=NUL", "-c", "core.fsmonitor=false", "-c", "core.pager=cat", "-c", "diff.external=", "-c", "protocol.allow=never",
        "-c", "log.showSignature=false", "-c", "color.ui=false",
    ];

    [Fact]
    public void Each_action_has_its_fixed_vector_with_the_path_after_the_separator()
    {
        Assert.Equal([.. Global, "status", "--porcelain=v1", "--branch", "--"], GitCommand.Arguments(new RepoArguments("status")), StringComparer.Ordinal);
        Assert.Equal([.. Global, "diff", "--no-ext-diff", "--no-textconv", "--cached", "--", "src/a.cs"], GitCommand.Arguments(new RepoArguments("diff", "src/a.cs", Staged: true)), StringComparer.Ordinal);
        Assert.Equal([.. Global, "log", "--no-textconv", "--max-count=20", "--"], GitCommand.Arguments(new RepoArguments("log")), StringComparer.Ordinal);
        Assert.Equal([.. Global, "log", "--no-textconv", "--max-count=200", "--", "a.txt"], GitCommand.Arguments(new RepoArguments("log", "a.txt", Max: 200)), StringComparer.Ordinal);
        Assert.Equal([.. Global, "show", "--no-ext-diff", "--no-textconv", "HEAD~2", "--"], GitCommand.Arguments(new RepoArguments("show", "ignored.txt", Rev: "HEAD~2")), StringComparer.Ordinal);
        Assert.Equal([.. Global, "blame", "--no-textconv", "--", "--output=evil.txt"], GitCommand.Arguments(new RepoArguments("blame", "--output=evil.txt")), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("abcd")]
    [InlineData("0123456789abcdef0123456789ABCDEF01234567")]
    [InlineData("HEAD")]
    [InlineData("HEAD~1000")]
    public void A_revision_of_the_one_form_is_taken(string rev) => Assert.Equal(rev, GitCommand.Revision(rev));

    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("0123456789abcdef0123456789abcdef012345678")]
    [InlineData("main")]
    [InlineData("HEAD^")]
    [InlineData("HEAD~1001")]
    [InlineData("--output=evil.txt")]
    [InlineData("HEAD~1 --stat")]
    public void Any_other_revision_is_refused(string? rev) =>
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => GitCommand.Revision(rev)).Code);

    [Fact]
    public void A_log_beyond_its_bound_a_blame_without_a_file_and_an_unknown_action_are_refused()
    {
        Assert.Throws<ToolException>(() => GitCommand.Arguments(new RepoArguments("log", Max: 201)));
        Assert.Throws<ToolException>(() => GitCommand.Arguments(new RepoArguments("log", Max: 0)));
        Assert.Throws<ToolException>(() => GitCommand.Arguments(new RepoArguments("blame")));
        Assert.Throws<ToolException>(() => GitCommand.Arguments(new RepoArguments("push")));
        Assert.Equal("\"C:\\Program Files\\Git\\git.exe\" \"--no-pager\" \"a b\"", GitCommand.CommandLine(@"C:\Program Files\Git\git.exe", ["--no-pager", "a b"]));
    }
}
