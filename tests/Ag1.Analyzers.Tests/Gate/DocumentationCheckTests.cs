using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// Documentation truthfulness (P8.4 contract 7, AC-8.08; plan revision 128, design notes H7): the command
/// lines and paths a document quotes, and each command word checked against its parent's own list of commands.
/// </summary>
public sealed class DocumentationCheckTests
{
    private const string Root = """
        Usage:
          ag1s [command] [options]

        Options:
          -?, -h, --help  Show help and usage information

        Commands:
          run               Work in a workspace.
          workspace         Grant, revoke and list the directories.
          undo <operation>  Undo one write or edit: the file gets back its content
                            from before the change.
        """;

    private const string Workspace = """
        Commands:
          grant <dir>   Let the agent's sandbox read and change this directory.
          list          List the granted workspaces.
        """;

    [Fact]
    public void Command_lines_come_from_code_spans_and_fenced_blocks_without_their_comments()
    {
        const string Markdown = "Run `ag1s run --workspace C:\\a` or:\n\n```\nag1s workspace grant C:\\a   # asks first\nnot a command\n```\n\nThen `ag1s-probe cleanup` and `ag1s run --workspace C:\\a` again.\n";

        IReadOnlyList<IReadOnlyList<string>> commands = DocumentationCheck.Commands(Markdown);

        Assert.Equal(2, commands.Count);
        Assert.Equal(["run", "--workspace", "C:\\a"], commands[0]);
        Assert.Equal(["workspace", "grant", "C:\\a"], commands[1]);
    }

    [Fact]
    public void A_help_texts_commands_are_its_listed_names_and_not_their_wrapped_lines() =>
        Assert.Equal(["run", "undo", "workspace"], DocumentationCheck.CommandNames(Root).Order(StringComparer.Ordinal), StringComparer.Ordinal);

    [Theory]
    [InlineData("workspace grant C:\\a", null)]
    [InlineData("run --prompt x", null)]
    [InlineData("workspace frobnicate", "'ag1s workspace frobnicate': 'frobnicate' is not a command of 'ag1s workspace'")]
    [InlineData("setup install", "'ag1s setup': 'setup' is not a command of 'ag1s'")]
    public async Task Each_command_word_must_be_listed_by_its_parent(string line, string? problem)
    {
        Task<string> Help(IReadOnlyList<string> path) => Task.FromResult(path switch
        {
            [] => Root,
            ["workspace"] => Workspace,
            _ => "Usage:\n  ag1s something <argument>\n",
        });

        Assert.Equal(problem, await DocumentationCheck.ProblemAsync(line.Split(' '), Help));
    }

    [Fact]
    public void Every_repository_path_the_documents_quote_exists()
    {
        foreach (string document in DocumentationCheck.Documents)
        {
            string markdown = File.ReadAllText(Path.Combine(RepositoryRoot.Path, document));
            Assert.All(DocumentationCheck.Paths(markdown), path => Assert.True(File.Exists(Path.Combine(RepositoryRoot.Path, path)) || Directory.Exists(Path.Combine(RepositoryRoot.Path, path)), document + ": " + path));
        }
    }
}
