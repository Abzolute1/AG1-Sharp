using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s mcp search|show|refresh</c>, <c>ag1s mcp add &lt;id&gt;</c>, and <c>ag1s mcp on|off|update</c> (the owner's request of
/// 2026-12-03): the catalog in plain words. A key or token is typed at the console, never on the command line, and never shown.
/// </summary>
internal static class McpCatalogCommands
{
    /// <summary>Adds the catalog's commands to <paramref name="mcp"/>, and <c>add &lt;id&gt;</c> to its <paramref name="add"/>.</summary>
    public static void AddTo(CliContext context, Command mcp, Command add)
    {
        ArgumentNullException.ThrowIfNull(mcp);
        ArgumentNullException.ThrowIfNull(add);
        mcp.Subcommands.Add(Search(context));
        mcp.Subcommands.Add(Show(context));
        mcp.Subcommands.Add(Refresh(context));
        mcp.Subcommands.Add(Switch(context, on: true));
        mcp.Subcommands.Add(Switch(context, on: false));
        mcp.Subcommands.Add(Update(context));
        AddFromCatalog(context, add);
    }

    private static Command Search(CliContext context)
    {
        var words = new Argument<string[]>("words") { Description = "Words to look for in names, publishers and descriptions; none for every server.", Arity = ArgumentArity.ZeroOrMore };
        var category = new Option<string?>("--category") { Description = "featured, local, remote, no-credentials or new; every server when left out." };
        var page = new Option<int?>("--page") { Description = "Which page of 30 to show, from 1." };
        var command = new Command("search", "Search the catalog of MCP servers you can add.");
        command.Arguments.Add(words);
        command.Options.Add(category);
        command.Options.Add(page);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            int number = Math.Max(1, parsed.GetValue(page) ?? 1);
            string? cursor = number == 1 ? null : ((number - 1) * 30).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string query = string.Join(' ', parsed.GetValue(words) ?? []);
            McpCatalogPageBody found = await link.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, new McpCatalogListBody(query.Length == 0 ? null : query, parsed.GetValue(category), cursor), token).ConfigureAwait(false);
            if (found.Recent.Count > 0)
            {
                context.Terminal.Write("Recently added\n");
                Write(context, found.Recent);
                context.Terminal.Write("\nMore servers\n");
            }

            Write(context, found.Entries);
            string at = found.Source.FetchedAt.Length >= 10 ? found.Source.FetchedAt[..10] : found.Source.FetchedAt;
            context.Terminal.Write($"\n{found.Total} servers match. From the {(found.Source.Bundled ? "catalog shipped with AG1 Sharp" : "official MCP registry")}, read {at}.");
            context.Terminal.Write(found.NextCursor is null ? "\n" : $" More with --page {number + 1}.\n");
            context.Terminal.Write("'ag1s mcp show <id>' reviews one; 'ag1s mcp refresh' reads the registry again.\n");
            if (found.Source.Note is { } note)
            {
                context.Terminal.Write(Sanitizer.Clean(note) + "\n");
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Show(CliContext context)
    {
        var id = new Argument<string>("id") { Description = "The server's id, as search shows it." };
        var command = new Command("show", "Review a catalog server: its publisher, its ways to connect and what each needs.");
        command.Arguments.Add(id);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            McpCatalogDetailBody detail = await link.CallAsync<McpCatalogShowBody, McpCatalogDetailBody>(McpCatalogMethods.Show, new McpCatalogShowBody(parsed.GetValue(id)!), token).ConfigureAwait(false);
            McpCatalogEntryBody entry = detail.Entry;
            context.Terminal.Write($"{Sanitizer.Clean(entry.Name)}  {entry.Version}  by {Sanitizer.Clean(entry.Publisher)}{(entry.Installed is { } added ? "  (added as " + added + ")" : string.Empty)}\n");
            context.Terminal.Write($"{Sanitizer.Clean(detail.About)}\n");
            Line(context, "Website", detail.Website);
            Line(context, "Source", detail.Repository);
            Line(context, "Deprecated", detail.StatusNote);
            McpCatalogIconResultBody logo = await link.CallAsync<McpCatalogIconBody, McpCatalogIconResultBody>(McpCatalogMethods.Icon, new McpCatalogIconBody(entry.Id), token).ConfigureAwait(false);
            Line(context, "Logo", logo.From switch
            {
                "record" => "its own, named in its record",
                "github" => "the avatar of its GitHub account",
                "site" => "its website's icon",
                _ => "none found; the desktop shows its initials",
            });
            context.Terminal.Write($"\n{detail.Review}\n");
            foreach (McpCatalogOptionBody option in detail.Options)
            {
                context.Terminal.Write($"\n{option.Id}  {Sanitizer.Clean(option.Label)}\n  {Sanitizer.Clean(option.Summary)}\n");
                Line(context, "  Cannot be added", option.Unsupported);
                Line(context, "  Needs", option.Needs);
                foreach (McpCatalogAccessBody access in option.Access)
                {
                    string state = access.Available ? access.Recommended ? "offered first" : "can be chosen" : "not available: " + access.Why;
                    context.Terminal.Write($"  --access {access.Id}: {access.Label}. {access.Risk} ({state})\n");
                }

                foreach (McpCatalogInputBody input in option.Inputs)
                {
                    string kind = input.Secret ? "secret, typed when you add it" : input.Required ? "needed" : "optional";
                    context.Terminal.Write($"  {input.Name} ({kind}){(input.Description is { } words ? ": " + Sanitizer.Clean(words) : string.Empty)}\n");
                }
            }

            context.Terminal.Write($"\n{detail.ToolsNote}\nAdd it with: ag1s mcp add {entry.Id} --option <id>\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Refresh(CliContext context)
    {
        var command = new Command("refresh", "Read the official MCP registry again, now. The desktop also reads it when you open Discover and the copy is a day old.");
        command.SetAction((_, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            context.Terminal.Write("Reading the MCP registry...\n");
            McpCatalogSourceBody source = await link.CallAsync<EmptyBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new EmptyBody(), token).ConfigureAwait(false);
            context.Terminal.Write($"The catalog holds {source.Count:N0} servers, read now from {source.Address}.\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Switch(CliContext context, bool on)
    {
        var server = new Argument<string>("server") { Description = "The server's name." };
        var command = new Command(on ? "on" : "off", on ? "Turn a server you turned off on again." : "Turn a server off without removing it: nothing starts it and its tools are not offered.");
        command.Arguments.Add(server);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            _ = await link.CallAsync<McpSwitchBody, McpListBody>(McpCatalogMethods.Switch, new McpSwitchBody(parsed.GetValue(server)!, on), token).ConfigureAwait(false);
            context.Terminal.Write($"{parsed.GetValue(server)} is {(on ? "on" : "off")}.\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Update(CliContext context)
    {
        var server = new Argument<string>("server") { Description = "The server's name." };
        var workspace = new Option<string?>("--workspace") { Description = "The folder a local server is tested in; AG1 Sharp's own when left out." };
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command("update", "Add the catalog's newer version of a server in its place; you are shown what will run first.");
        command.Arguments.Add(server);
        command.Options.Add(workspace);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => Admin.WithHostAsync(context, start: true, async link =>
        {
            WorkspaceId? folder = await FolderAsync(context, link, parsed.GetValue(workspace), token).ConfigureAwait(false);
            McpCatalogAddedBody added = await ControlCall.RunAsync<McpCatalogUpdateBody, McpCatalogAddedBody>(context, link, McpCatalogMethods.Update, new McpCatalogUpdateBody(parsed.GetValue(server)!, null, folder), script, token).ConfigureAwait(false);
            return Added(context, added);
        }, token), token));
        return command;
    }

    private static void AddFromCatalog(CliContext context, Command add)
    {
        var id = new Argument<string?>("id") { Description = "A catalog server's id, as search shows it.", Arity = ArgumentArity.ZeroOrOne };
        var option = new Option<string?>("--option") { Description = "The way to connect, as show lists it; the first that can be added when left out." };
        var access = new Option<string?>("--access") { Description = "For a package: contained (a sandbox, no internet) or full (your full rights)." };
        var value = new Option<string[]>("--value") { Description = "A setting that is not secret, as NAME=value. May be given again. Secrets are typed when asked." };
        var name = new Option<string?>("--name") { Description = "The name to give the server; one is made from its id when left out." };
        var workspace = new Option<string?>("--workspace") { Description = "The folder a local server is tested in; AG1 Sharp's own when left out." };
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        add.Arguments.Add(id);
        add.Options.Add(option);
        add.Options.Add(access);
        add.Options.Add(value);
        add.Options.Add(name);
        add.Options.Add(workspace);
        if (context.Offline)
        {
            add.Options.Add(approveScript);
        }

        add.SetAction((parsed, token) =>
        {
            if (parsed.GetValue(id) is not { } entry)
            {
                context.Terminal.WriteError("ag1s: name a catalog server ('ag1s mcp search' lists them), or add one by hand with: ag1s mcp add stdio|http");
                return Task.FromResult(ExitCodes.Usage);
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string given in parsed.GetValue(value) ?? [])
            {
                int equals = given.IndexOf('=', StringComparison.Ordinal);
                if (equals < 1)
                {
                    context.Terminal.WriteError("ag1s: a setting is written NAME=value.");
                    return Task.FromResult(ExitCodes.Usage);
                }

                values[given[..equals]] = given[(equals + 1)..];
            }

            return Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => Admin.WithHostAsync(context, start: true, async link =>
            {
                McpCatalogDetailBody detail = await link.CallAsync<McpCatalogShowBody, McpCatalogDetailBody>(McpCatalogMethods.Show, new McpCatalogShowBody(entry), token).ConfigureAwait(false);
                McpCatalogOptionBody? chosen = parsed.GetValue(option) is { } named
                    ? detail.Options.FirstOrDefault(candidate => string.Equals(candidate.Id, named, StringComparison.Ordinal))
                    : detail.Options.FirstOrDefault(static candidate => candidate.Supported);
                if (chosen is null)
                {
                    context.Terminal.WriteError($"ag1s: {Sanitizer.Clean(detail.Entry.Name)} has no such way to connect that can be added; 'ag1s mcp show {entry}' lists its ways.");
                    return ExitCodes.Usage;
                }

                if (!AskSecrets(context, chosen, values, token))
                {
                    return ExitCodes.Usage;
                }

                try
                {
                    WorkspaceId? folder = await FolderAsync(context, link, parsed.GetValue(workspace), token).ConfigureAwait(false);
                    var body = new McpCatalogAddBody(detail.Entry.Id, chosen.Id, values, parsed.GetValue(access), parsed.GetValue(name), folder);
                    McpCatalogAddedBody added = await ControlCall.RunAsync<McpCatalogAddBody, McpCatalogAddedBody>(context, link, McpCatalogMethods.Add, body, script, token).ConfigureAwait(false);
                    return Added(context, added);
                }
                finally
                {
                    foreach (string key in values.Keys.ToArray())
                    {
                        values[key] = string.Empty;
                    }
                }
            }, token), token);
        });
    }

    /// <summary>Asks for each secret input at the console, with nothing echoed; false when one that is needed was not given.</summary>
    private static bool AskSecrets(CliContext context, McpCatalogOptionBody option, Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        foreach (McpCatalogInputBody input in option.Inputs.Where(input => input.Secret && !values.ContainsKey(input.Name)))
        {
            if (!context.Terminal.IsInteractive)
            {
                if (input.Required)
                {
                    context.Terminal.WriteError($"ag1s: {input.Name} is a secret, typed at a console; run this at one.");
                    return false;
                }

                continue;
            }

            context.Terminal.Write($"{input.Name}{(input.Description is { } words ? " (" + Sanitizer.Clean(words) + ")" : string.Empty)}, not shown; Enter {(input.Required ? "to go on" : "alone to skip")}: ");
            byte[]? typed = SecretCommands.ReadHidden(context.Terminal, cancellationToken);
            context.Terminal.Write("\n");
            try
            {
                if (typed is { Length: > 0 })
                {
                    values[input.Name] = Encoding.UTF8.GetString(typed);
                }
                else if (input.Required)
                {
                    context.Terminal.WriteError($"ag1s: {input.Name} is needed; nothing was added.");
                    return false;
                }
            }
            finally
            {
                if (typed is not null)
                {
                    CryptographicOperations.ZeroMemory(typed);
                }
            }
        }

        return true;
    }

    private static async Task<WorkspaceId?> FolderAsync(CliContext context, Hosting.HostLink link, string? directory, CancellationToken cancellationToken) =>
        directory is null ? null : (await Admin.FindWorkspaceAsync(context, link, directory, offerGrant: false, script: null, cancellationToken).ConfigureAwait(false))?.WorkspaceId;

    private static int Added(CliContext context, McpCatalogAddedBody added)
    {
        context.Terminal.Write($"added  {added.Server.Name}  {added.Server.Transport}{(added.Server.Access is { } how ? "  " + (string.Equals(how, McpCatalogAccess.Full, StringComparison.Ordinal) ? "with your full rights" : "in a sandbox") : string.Empty)}\n");
        McpSetupCommands.WriteServer(context, added.Server);
        if (added.Installed is { } folder)
        {
            context.Terminal.Write($"  installed in {folder}\n");
        }

        McpSetupCommands.Write(context, added.Test);
        context.Terminal.Write($"Each tool waits for your approval: ag1s mcp approve {added.Server.Name} <tool> --workspace <dir>\n");
        return added.Test.Ok ? ExitCodes.Success : ExitCodes.Failure;
    }

    private static void Write(CliContext context, IReadOnlyList<McpCatalogEntryBody> entries)
    {
        foreach (McpCatalogEntryBody entry in entries)
        {
            string where = (entry.Remote, entry.Local) switch
            {
                (true, true) => "remote, local",
                (true, false) => "remote",
                _ => "local",
            };
            string marks = (entry.CredentialsRequired ? ", needs a key" : string.Empty) + (entry.Installed is { } added ? ", added as " + added : string.Empty) + (entry.UpdateAvailable ? ", newer version" : string.Empty) + (entry.Deprecated ? ", deprecated" : string.Empty);
            context.Terminal.Write($"  {entry.Id}  {Sanitizer.Clean(entry.Name)} {entry.Version}  ({where}{marks})\n    {Sanitizer.Clean(entry.Description)}\n");
        }
    }

    private static void Line(CliContext context, string label, string? text)
    {
        if (text is not null)
        {
            context.Terminal.Write($"{label}: {Sanitizer.Clean(text)}\n");
        }
    }
}
