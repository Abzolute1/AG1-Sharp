using System.CommandLine;
using Ag1.Cli.Commands;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli;

/// <summary>The command tree of <c>ag1s</c> (design spec P3.4 contract 10).</summary>
internal static class CliApp
{
    public const string VersionOption = "--version";

    /// <summary>Runs one command line and returns its exit code.</summary>
    public static async Task<int> RunAsync(CliContext context, string[] args, CancellationToken cancellationToken)
    {
        if (args is [VersionOption])
        {
            context.Terminal.Write($"ag1s {context.BuildId}\n");
            return ExitCodes.Success;
        }

        if (CliHelp.Asks(args))
        {
            context.Terminal.Write(CliHelp.Text(context.BuildId));
            return ExitCodes.Success;
        }

        if (args.Length == 0)
        {
            // A person at a terminal who types just 'ag1s' chats in the folder they are in (audit 2026-12-02, P12); a script is shown
            // what it can run instead.
            if (!context.Terminal.IsInteractive)
            {
                context.Terminal.Write(CliHelp.Text(context.BuildId));
                return ExitCodes.Usage;
            }

            return await RunCommand.RunAsync(context, new RunRequest(context.CurrentFolder, null, null, null, null, null), cancellationToken).ConfigureAwait(false);
        }

        var root = new RootCommand("AG1 Sharp: a coding agent that works inside a sandbox, in the directories you grant it.");
        root.Subcommands.Add(RunCommand.Create(context));
        root.Subcommands.Add(WorkspaceCommands.Create(context));
        root.Subcommands.Add(ToolchainCommands.Create(context));
        root.Subcommands.Add(SessionCommands.Create(context));
        root.Subcommands.Add(GoalCommands.Create(context));
        root.Subcommands.Add(PlanCommands.Create(context));
        var budget = new Command("budget", "Review the budget of a session's goal.");
        budget.Subcommands.Add(GoalCommands.Decision(context, "resolve", "Review the model requests of a session's goal that never reported their usage; they stay charged in full.", UiMethods.BudgetResolve));
        root.Subcommands.Add(budget);
        root.Subcommands.Add(UndoCommand.Create(context));
        root.Subcommands.Add(ContextCommands.Create(context));
        root.Subcommands.Add(MemoryCommands.Create(context));
        root.Subcommands.Add(McpCommands.Create(context));
        root.Subcommands.Add(GitHubCommands.Create(context));
        root.Subcommands.Add(HostCommands.CreatePolicy(context));
        root.Subcommands.Add(HostCommands.CreateHost(context));
        root.Subcommands.Add(SecretCommands.Create(context));
        root.Subcommands.Add(ModelCommands.Create(context));
        root.Subcommands.Add(UsageCommands.Create(context));
        root.Subcommands.Add(ProviderCommands.Create(context));
        root.Subcommands.Add(LocalCommands.Create(context));
        root.Subcommands.Add(SkillCommands.Create(context));
        root.Subcommands.Add(SetupCommands.Create(context));
        ParseResult parsed = root.Parse(args);
        if (parsed.Errors.Count > 0)
        {
            foreach (var error in parsed.Errors)
            {
                context.Terminal.WriteError($"ag1s: {error.Message}");
            }

            context.Terminal.WriteError("ag1s: 'ag1s --help' lists the commands.");
            return ExitCodes.Usage;
        }

        try
        {
            // No stack trace is ever printed (audit 2026-12-02, P12): what a command did not expect is said in one line.
            return await parsed.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unexpected) when (unexpected is not OutOfMemoryException)
        {
            context.Terminal.WriteError($"ag1s: the command failed in a way it did not expect ({unexpected.GetType().Name}: {Terminal.Sanitizer.Clean(unexpected.Message).ReplaceLineEndings(" ")}). Try it again; if it keeps failing, 'ag1s host logs' may say why.");
            return ExitCodes.Failure;
        }
    }
}
