using System.Globalization;

namespace Ag1.Gate.Steps;

/// <summary>
/// G14, documentation truthfulness (P8.4 contract 7, AC-8.08; plan revision 128, design notes H7): every
/// command line <see cref="DocumentationCheck.Documents"/> quote names commands the published client lists in its own help, and
/// every repository path they quote exists.
/// </summary>
internal sealed class DocumentationStep : GateStep
{
    public override string Id => "G14";

    public override string Title => "documentation truthfulness";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        string client = Path.Combine(ClientPublishStep.InstallDirectory(context), "ag1s.exe");
        if (!File.Exists(client))
        {
            return StepVerdict.Fail("the published client is missing; G7 publishes it");
        }

        var helps = new Dictionary<string, string>(StringComparer.Ordinal);
        async Task<string> HelpAsync(IReadOnlyList<string> path)
        {
            string key = string.Join(' ', path);
            if (!helps.TryGetValue(key, out string? help))
            {
                CommandResult run = await context.RunAsync(new CommandSpec(client, [.. path, "--help"], "help-" + (key.Length == 0 ? "ag1s" : key.Replace(' ', '-'))), cancellationToken).ConfigureAwait(false);
                help = run.Output;
                helps[key] = help;
            }

            return help;
        }

        var problems = new List<string>();
        int commands = 0;
        int paths = 0;
        foreach (string document in DocumentationCheck.Documents)
        {
            string markdown = await File.ReadAllTextAsync(Path.Combine(context.RepositoryRoot, document), cancellationToken).ConfigureAwait(false);
            foreach (IReadOnlyList<string> words in DocumentationCheck.Commands(markdown))
            {
                commands++;
                if (await DocumentationCheck.ProblemAsync(words, HelpAsync).ConfigureAwait(false) is { } problem)
                {
                    problems.Add(document + ": " + problem);
                }
            }

            foreach (string path in DocumentationCheck.Paths(markdown))
            {
                paths++;
                string full = Path.Combine(context.RepositoryRoot, path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    problems.Add($"{document}: '{path}' does not exist in the repository");
                }
            }
        }

        string summary = string.Create(CultureInfo.InvariantCulture, $"{commands} command lines and {paths} paths in {DocumentationCheck.Documents.Count} documents");
        return problems.Count == 0 ? StepVerdict.Pass(summary + " are true") : StepVerdict.Fail(summary + ": " + string.Join("; ", problems));
    }
}
