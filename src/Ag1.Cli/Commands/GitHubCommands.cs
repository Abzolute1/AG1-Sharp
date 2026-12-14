using System.CommandLine;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s github status|connect|disconnect|repos|access|activity</c> (the owner's request of 2026-12-03): GitHub connected without
/// pasting a token, the owner's repositories, the table of how far models may reach them, and what models did there, in plain words.
/// </summary>
internal static class GitHubCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("github", "Connect GitHub and choose how far models may reach your repositories.");
        command.Subcommands.Add(Status(context));
        command.Subcommands.Add(Connect(context));
        command.Subcommands.Add(Disconnect(context));
        command.Subcommands.Add(Repos(context));
        command.Subcommands.Add(GitHubAccessCommands.Create(context));
        command.Subcommands.Add(GitHubActivityCommands.Create(context));
        return command;
    }

    /// <summary>
    /// The status in a few lines: how it is connected, what it may do, until when and whether it renews by itself, where AG1 Sharp's app
    /// is installed and where to change that, what is wrong, the pages that belong with it, and what is left after a disconnect.
    /// </summary>
    public static void Write(CliContext context, GitHubStatusBody status)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(status);
        ITerminal terminal = context.Terminal;
        terminal.Write($"{Sanitizer.Clean(status.Summary)}\n");
        if (status.Connected)
        {
            if (status.WayWords is { } way)
            {
                terminal.Write($"  Connected with {Sanitizer.Clean(way)}\n");
            }

            if (status.TokenKind is { } kind)
            {
                terminal.Write($"  {Sanitizer.Clean(kind)}{(status.Scopes.Count > 0 ? "; scopes: " + string.Join(", ", status.Scopes.Select(Sanitizer.Clean)) : string.Empty)}\n");
            }

            if (status.Permissions is { } permissions)
            {
                terminal.Write($"  What AG1 Sharp may do on GitHub: {Sanitizer.Clean(permissions)}\n");
            }

            terminal.Write((status.Renews, status.ExpiresAt) switch
            {
                (true, { } until) => $"  The sign-in renews by itself until {Sanitizer.Clean(until)}\n",
                (true, null) => "  The sign-in renews by itself\n",
                (false, { } expires) => $"  Expires {Sanitizer.Clean(expires)}\n",
                _ => string.Empty,
            });
            if (status.Installations is { Count: > 0 } installations)
            {
                terminal.Write("  AG1 Sharp's GitHub app is installed on:\n");
                foreach (GitHubInstallationBody installation in installations)
                {
                    terminal.Write($"    {Sanitizer.Clean(installation.Words)}. Change which repositories: {Sanitizer.Clean(installation.ChangePage)}\n");
                }
            }
        }

        if (status.Problem is { } problem)
        {
            terminal.Write($"  {Sanitizer.Clean(problem)}\n");
        }

        foreach (GitHubLinkBody link in status.Links ?? [])
        {
            terminal.Write($"  {Sanitizer.Clean(link.Words)}: {Sanitizer.Clean(link.Page)}\n");
        }

        if (status.Next is { } next)
        {
            terminal.Write($"  {Sanitizer.Clean(next)}\n");
        }

        if (!status.Connected)
        {
            foreach (GitHubWayBody way in status.Ways)
            {
                terminal.Write($"  {way.Label}: {(way.Available ? way.Detail : "not available. " + way.Detail)}\n");
            }
        }
    }

    private static Command Status(CliContext context)
    {
        var check = new Option<bool>("--check") { Description = "Ask GitHub now who the token belongs to and what it may do." };
        var command = new Command("status", "Whether GitHub is connected, as whom and how.");
        command.Options.Add(check);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            Write(context, await link.CallAsync<GitHubStatusRequestBody, GitHubStatusBody>(GitHubMethods.Status, new GitHubStatusRequestBody(parsed.GetValue(check)), token).ConfigureAwait(false));
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Connect(CliContext context)
    {
        var with = new Option<string?>("--with") { Description = "device (GitHub's own sign-in) or cli (the GitHub CLI's); the first that is available when left out." };
        var command = new Command("connect", "Connect GitHub in your browser with a one-time code; your password never reaches AG1 Sharp.");
        command.Options.Add(with);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            GitHubConnectBody flow = await link.CallAsync<GitHubConnectStartBody, GitHubConnectBody>(GitHubMethods.ConnectStart, new GitHubConnectStartBody(parsed.GetValue(with)), token).ConfigureAwait(false);
            if (flow.Code is { } code)
            {
                context.Terminal.Write($"Your code: {code}\nOpen {flow.Page ?? "https://github.com/login/device"} if it did not open, enter the code and approve. Waiting...\n");
            }

            try
            {
                while (string.Equals(flow.State, "waiting", StringComparison.Ordinal))
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(flow.IntervalSeconds, 1, 30)), context.Time, token).ConfigureAwait(false);
                    flow = await link.CallAsync<GitHubFlowBody, GitHubConnectBody>(GitHubMethods.ConnectPoll, new GitHubFlowBody(flow.FlowId), token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                _ = await link.CallAsync<GitHubFlowBody, GitHubConnectBody>(GitHubMethods.ConnectCancel, new GitHubFlowBody(flow.FlowId), CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            if (flow.Status is { } status)
            {
                Write(context, status);
                return ExitCodes.Success;
            }

            context.Terminal.WriteError($"ag1s: {Sanitizer.Clean(flow.Message)}");
            return ExitCodes.Failure;
        }, token));
        return command;
    }

    private static Command Disconnect(CliContext context)
    {
        var command = new Command("disconnect", "Remove AG1 Sharp's copy of the GitHub token. The GitHub CLI and your other apps stay signed in.");
        command.SetAction((_, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            GitHubStatusBody after = await link.CallAsync<EmptyBody, GitHubStatusBody>(GitHubMethods.Disconnect, new EmptyBody(), token).ConfigureAwait(false);
            context.Terminal.Write("Disconnected. AG1 Sharp no longer holds a GitHub token; the GitHub CLI and your other apps stay signed in.\n");

            // What is left on GitHub, such as the app's installation, and where to remove it.
            context.Terminal.Write(after.Next is { } next ? Sanitizer.Clean(next) + "\n" : string.Empty);
            foreach (GitHubLinkBody page in after.Links ?? [])
            {
                context.Terminal.Write($"  {Sanitizer.Clean(page.Words)}: {Sanitizer.Clean(page.Page)}\n");
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Repos(CliContext context)
    {
        var words = new Argument<string[]>("words") { Description = "Words to look for in names and descriptions.", Arity = ArgumentArity.ZeroOrMore };
        var page = new Option<int?>("--page") { Description = "Which page of 30, from 1." };
        var refresh = new Option<bool>("--refresh") { Description = "Read GitHub again rather than what was read in the last two minutes." };
        var command = new Command("repos", "List your repositories with how far models may reach each.");
        command.Arguments.Add(words);
        command.Options.Add(page);
        command.Options.Add(refresh);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            string query = string.Join(' ', parsed.GetValue(words) ?? []);
            GitHubReposBody listed = await link.CallAsync<GitHubReposListBody, GitHubReposBody>(GitHubMethods.ReposList, new GitHubReposListBody(query.Length == 0 ? null : query, parsed.GetValue(page), parsed.GetValue(refresh)), token).ConfigureAwait(false);
            foreach (GitHubRepoBody repository in listed.Repositories)
            {
                string access = repository.Access switch
                {
                    "none" => "no access",
                    "read" => "read only",
                    _ => "read and write",
                };
                context.Terminal.Write($"  {repository.FullName}{(repository.Private ? " (private)" : string.Empty)}  models: {access}{(repository.Rule ? " (its own rule)" : string.Empty)}\n");
            }

            context.Terminal.Write($"{listed.Total} repositories, page {listed.Page} of {listed.Pages}. Owners: {string.Join(", ", listed.Owners)}.\n");
            if (listed.Note is { } note)
            {
                context.Terminal.Write(note + "\n");
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }
}
