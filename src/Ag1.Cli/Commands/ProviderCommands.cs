using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s provider list|add|remove|check</c> (provider setup of 2026-12-03): the providers of the catalog and the servers found on this
/// PC, connected or not; a key typed without being shown, checked by the provider and stored, with no further question, since typing
/// it at the owner's console is the owner's say-so; and what each key unlocks. Nothing of a key is ever shown but its fingerprint.
/// </summary>
internal static class ProviderCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("provider", "Set up model providers: add a key, and see the models it unlocks.");
        command.Subcommands.Add(List(context));
        command.Subcommands.Add(Add(context));
        command.Subcommands.Add(WithId(context, "remove", "Remove a provider's key; its models leave the model picker.", static (link, id, token) => link.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderRemoveKey, new ProviderRefBody(id), token)));
        command.Subcommands.Add(WithId(context, "check", "Check a provider's key again, or a server on this PC, and read its models.", static (link, id, token) => link.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderCheck, new ProviderRefBody(id), token)));
        return command;
    }

    /// <summary>The lines of one provider: its state, then its models shown in the picker.</summary>
    internal static IEnumerable<string> Lines(ProviderBody provider, bool models)
    {
        ArgumentNullException.ThrowIfNull(provider);
        string state = provider.Connected
            ? string.Equals(provider.Kind, ProviderWords.Local, StringComparison.Ordinal) ? "on this PC" : "connected" + (provider.Fingerprint8 is { } print ? $" (key {print})" : string.Empty)
            : provider.NeedsKey ? "no key" : "not set up";
        string tested = provider.Connected ? provider.Tested ? ", tested" : ", untested" : string.Empty;
        string check = provider.Check is { } outcome && !string.Equals(outcome, ProviderWords.CheckOk, StringComparison.Ordinal) ? $", last check {outcome}" : string.Empty;
        yield return Sanitizer.Clean($"{provider.Id,-20} {provider.DisplayName,-28} {state}{tested}{check}  [{provider.Support}]");
        if (provider.SupportNote is { } note)
        {
            yield return Sanitizer.Clean($"    {note}");
        }

        if (provider.CheckWords is { } words)
        {
            yield return Sanitizer.Clean($"    the provider said: {words}");
        }

        if (!models)
        {
            yield break;
        }

        foreach (ModelInfoBody model in provider.Models.Where(static model => model.Shown))
        {
            string levels = model.Reasoning.Levels.Count == 0 ? "default reasoning" : string.Join(" ", model.Reasoning.Levels.Select(level => string.Equals(level.Value, model.Reasoning.Default, StringComparison.Ordinal) ? level.Value + "*" : level.Value));
            string window = model.ContextWindow is { } tokens ? tokens.ToString("N0", CultureInfo.InvariantCulture) + " tokens" : "window unknown";
            string usable = model.Available ? string.Empty : string.Equals(model.Support, ProviderWords.Planned, StringComparison.Ordinal) ? "  (planned)" : "  (needs the key)";
            yield return Sanitizer.Clean($"    {model.Id,-28} {model.DisplayName,-24} {window,-16} {levels}{(model.Reasoning.Controllable ? string.Empty : " (not settable)")}{usable}");
        }
    }

    private static Command List(CliContext context)
    {
        var all = new Option<bool>("--models") { Description = "Show each provider's models too." };
        var command = new Command("list", "List the providers, whether each is connected, and with --models what each unlocks.");
        command.Options.Add(all);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            ProviderListBody listed = await link.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody(), token).ConfigureAwait(false);
            foreach (string line in listed.Providers.SelectMany(provider => Lines(provider, parsed.GetValue(all) || provider.Connected)))
            {
                context.Terminal.Write(line + "\n");
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }

    private static Command Add(CliContext context)
    {
        var id = new Argument<string>("id") { Description = "The provider's id, as 'ag1s provider list' shows it, such as anthropic or deepseek." };
        var url = new Option<string?>("--url") { Description = "For openai-compatible: the address up to its /v1, such as http://192.168.1.20:8000/v1." };
        var noKey = new Option<bool>("--no-key") { Description = "For openai-compatible: the address takes no key." };
        var command = new Command("add", "Add a provider's key, typed without being shown; the provider checks it before it is stored.");
        command.Arguments.Add(id);
        command.Options.Add(url);
        command.Options.Add(noKey);
        command.SetAction((parsed, token) =>
        {
            Uri? address = null;
            if (parsed.GetValue(url) is { } given && !Uri.TryCreate(given, UriKind.Absolute, out address))
            {
                context.Terminal.WriteError("ag1s: --url is an absolute URL, such as http://192.168.1.20:8000/v1.");
                return Task.FromResult(ExitCodes.Usage);
            }

            byte[]? key = [];
            if (!parsed.GetValue(noKey))
            {
                if (!context.Terminal.IsInteractive)
                {
                    context.Terminal.WriteError("ag1s: a key is typed at a console, never read from a file or a pipe.");
                    return Task.FromResult(ExitCodes.Usage);
                }

                context.Terminal.Write($"Key for {parsed.GetValue(id)} (not shown; Enter to check and store, Esc to leave): ");
                key = SecretCommands.ReadHidden(context.Terminal, token);
                context.Terminal.Write("\n");
                if (key is not { Length: > 0 })
                {
                    context.Terminal.WriteError("ag1s: nothing was stored.");
                    return Task.FromResult(ExitCodes.Failure);
                }
            }

            return Admin.WithHostAsync(context, start: true, async link =>
            {
                try
                {
                    ProviderBody added = await link.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody(parsed.GetValue(id)!, key, address), token).ConfigureAwait(false);
                    foreach (string line in Lines(added, models: true))
                    {
                        context.Terminal.Write(line + "\n");
                    }

                    return ExitCodes.Success;
                }
                finally
                {
                    Array.Clear(key);
                }
            }, token);
        });
        return command;
    }

    private static Command WithId(CliContext context, string name, string description, Func<Hosting.HostLink, string, CancellationToken, Task<ProviderBody>> call)
    {
        var id = new Argument<string>("id") { Description = "The provider's id, as 'ag1s provider list' shows it." };
        var command = new Command(name, description);
        command.Arguments.Add(id);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            ProviderBody provider = await call(link, parsed.GetValue(id)!, token).ConfigureAwait(false);
            foreach (string line in Lines(provider, models: true))
            {
                context.Terminal.Write(line + "\n");
            }

            return ExitCodes.Success;
        }, token));
        return command;
    }
}
