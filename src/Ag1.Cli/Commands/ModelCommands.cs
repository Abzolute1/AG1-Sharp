using System.CommandLine;
using System.Globalization;
using System.Net;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s model list|use|add|remove</c> (audit 2026-12-02, P1): which models the Host knows, which one a session or new sessions
/// use, and the owner's own profiles: a model on this machine, on the owner's network, or at any OpenAI-compatible or Anthropic
/// endpoint. A choice takes effect at the session's next turn, without a restart.
/// </summary>
internal static class ModelCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("model", "List the models, choose the one a session or new sessions use, or add and remove your own.");
        command.Subcommands.Add(List(context));
        command.Subcommands.Add(Use(context));
        command.Subcommands.Add(Add(context));
        command.Subcommands.Add(Remove(context));
        return command;
    }

    /// <summary>The lines of a list: one per profile, the one in use marked, then what is in use and what is wrong.</summary>
    internal static IEnumerable<string> Lines(ModelListBody listed)
    {
        foreach (ModelProfileBody profile in listed.Profiles)
        {
            string mark = string.Equals(profile.Id, listed.InUse, StringComparison.Ordinal) ? "*" : " ";
            string where = profile.Local ? "this machine" : profile.Private == true ? "your network" : profile.Origin;
            string window = profile.ContextWindow.ToString("N0", CultureInfo.InvariantCulture);
            string notes = string.Join(", ", new[] { profile.BuiltIn == true ? "built in" : "yours", profile.NeedsKey ? "needs a key" : null, profile.Effort is { } effort ? "effort " + effort : null, profile.Served is { } served ? "serves " + served : null }.OfType<string>());
            yield return Sanitizer.Clean($"{mark} {profile.Id,-20} {profile.Model,-24} {window,11} tokens  {where}  ({notes})");
        }

        string subject = listed.SessionId is { } session ? $"session {session}" : "new sessions";
        yield return listed.InUse is { } inUse
            ? $"{subject}: {inUse}, effort {listed.Effort ?? "the model's own"}{(listed.Fixed == true && listed.SessionId is null ? " (fixed by AG1S_PROVIDER for this run)" : string.Empty)}"
            : $"{subject}: no model chosen; choose one with  ag1s model use <id>";
        if (listed.Problem is { } problem)
        {
            yield return "problem: " + Sanitizer.Clean(problem);
        }
    }

    private static Command List(CliContext context)
    {
        Option<string?> session = SessionOption("The session whose model to show; new sessions' when left out.");
        var command = new Command("list", "List the models the Host knows; * marks the one in use.");
        command.Options.Add(session);
        command.SetAction((parsed, token) => WithSessionAsync(context, parsed.GetValue(session), id => Admin.WithHostAsync(context, start: true, async link =>
            Show(context, await link.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(id), token).ConfigureAwait(false)), token)));
        return command;
    }

    private static Command Use(CliContext context)
    {
        var id = new Argument<string>("id") { Description = "The model profile's id, as 'ag1s model list' shows it; 'default' to let a session follow new sessions' model." };
        Option<string?> session = SessionOption("The session to switch, from its next turn on; new sessions when left out.");
        var effort = new Option<string?>("--effort") { Description = "With --session: how hard the model thinks: " + string.Join(", ", ModelEffortWords.Every) + "." };
        effort.AcceptOnlyFromAmong([.. ModelEffortWords.Every]);
        var command = new Command("use", "Choose the model of a session, from its next turn on, or of new sessions.");
        command.Arguments.Add(id);
        command.Options.Add(session);
        command.Options.Add(effort);
        command.SetAction((parsed, token) => WithSessionAsync(context, parsed.GetValue(session), chosen =>
        {
            string named = parsed.GetValue(id)!;
            string? profile = chosen is not null && string.Equals(named, "default", StringComparison.Ordinal) ? null : named;
            if (parsed.GetValue(effort) is not null && chosen is null)
            {
                context.Terminal.WriteError("ag1s: --effort is chosen for a session (--session); a profile's own effort is set with 'ag1s model add --effort'.");
                return Task.FromResult(ExitCodes.Usage);
            }

            return Admin.WithHostAsync(context, start: true, async link =>
                Show(context, await link.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(profile, chosen, parsed.GetValue(effort)), token).ConfigureAwait(false), chosen is null ? profile : null), token);
        }));
        return command;
    }

    private static Command Add(CliContext context)
    {
        var id = new Argument<string>("id") { Description = "The new profile's id: lower-case letters, digits, '.', '-' or '_'." };
        var url = new Option<string>("--url") { Description = "The endpoint's base URL, such as http://127.0.0.1:11434 (Ollama), http://127.0.0.1:1234 (LM Studio), http://192.168.1.20:8080 or https://openrouter.ai/api.", Required = true };
        var model = new Option<string>("--model") { Description = "The model's id as the endpoint names it.", Required = true };
        var window = new Option<int>("--window") { Description = "The model's context window in tokens.", DefaultValueFactory = static _ => 131_072 };
        var output = new Option<int?>("--output") { Description = "The most tokens one answer may have; a quarter of the window, at most 32,768, when left out." };
        var key = new Option<string?>("--key") { Description = "The name of its key in the vault, stored with 'ag1s secret set provider <name>'." };
        var anthropic = new Option<bool>("--anthropic") { Description = "The endpoint speaks the Anthropic Messages API; OpenAI-compatible otherwise." };
        var network = new Option<string?>("--network") { Description = "Where it is: local (this machine), private (your network) or public. Read from the URL when left out." };
        network.AcceptOnlyFromAmong(ModelNetworks.Local, ModelNetworks.Private, ModelNetworks.Public);
        var effort = new Option<string?>("--effort") { Description = "The effort it asks for when a session names none: " + string.Join(", ", ModelEffortWords.Every) + "." };
        effort.AcceptOnlyFromAmong([.. ModelEffortWords.Every]);
        var makeDefault = new Option<bool>("--default") { Description = "New sessions use it from now on." };
        var command = new Command("add", "Add a model of your own, or replace one of the same id; a built-in one comes back with 'ag1s model remove'.");
        command.Arguments.Add(id);
        foreach (Option option in (Option[])[url, model, window, output, key, anthropic, network, effort, makeDefault])
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) =>
        {
            if (!Uri.TryCreate(parsed.GetValue(url), UriKind.Absolute, out Uri? baseUrl))
            {
                context.Terminal.WriteError("ag1s: --url is an absolute URL, such as http://127.0.0.1:11434.");
                return Task.FromResult(ExitCodes.Usage);
            }

            int tokens = parsed.GetValue(window);
            var body = new ModelAddBody(
                parsed.GetValue(id)!,
                parsed.GetValue(anthropic) ? ModelProtocols.Anthropic : ModelProtocols.OpenAiCompat,
                baseUrl,
                parsed.GetValue(model)!,
                tokens,
                parsed.GetValue(output) ?? Math.Min(32_768, tokens / 4),
                parsed.GetValue(network) ?? NetworkOf(baseUrl),
                parsed.GetValue(key),
                parsed.GetValue(effort),
                parsed.GetValue(makeDefault));
            return Admin.WithHostAsync(context, start: true, async link =>
                Show(context, await link.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd, body, token).ConfigureAwait(false), parsed.GetValue(makeDefault) ? parsed.GetValue(id) : null), token);
        });
        return command;
    }

    private static Command Remove(CliContext context)
    {
        var id = new Argument<string>("id") { Description = "The id of your profile." };
        var command = new Command("remove", "Remove a model of your own; a built-in one of that id comes back as it ships.");
        command.Arguments.Add(id);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
            Show(context, await link.CallAsync<ModelRemoveBody, ModelListBody>(UiMethods.ModelRemove, new ModelRemoveBody(parsed.GetValue(id)!), token).ConfigureAwait(false)), token));
        return command;
    }

    /// <summary>
    /// Where a URL's host is when the owner did not say: a loopback literal or <c>localhost</c> is this machine; a literal in a private
    /// range is the owner's network; anything else is public. The Host checks the addresses again whatever this says.
    /// </summary>
    internal static string NetworkOf(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (string.Equals(url.IdnHost, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return ModelNetworks.Local;
        }

        if (!IPAddress.TryParse(url.IdnHost.Trim('[', ']'), out IPAddress? address))
        {
            return ModelNetworks.Public;
        }

        if (IPAddress.IsLoopback(address))
        {
            return ModelNetworks.Local;
        }

        byte[] bytes = (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();
        bool isPrivate = bytes.Length == 4
            ? bytes[0] == 10 || (bytes[0] == 172 && (bytes[1] & 0xF0) == 16) || (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 100 && (bytes[1] & 0xC0) == 64)
            : (bytes[0] & 0xFE) == 0xFC;
        return isPrivate ? ModelNetworks.Private : ModelNetworks.Public;
    }

    private static int Show(CliContext context, ModelListBody listed, string? requestedDefault = null)
    {
        foreach (string line in Lines(listed))
        {
            context.Terminal.Write(line + "\n");
        }

        if (requestedDefault is not null && listed.Fixed == true && !string.Equals(requestedDefault, listed.InUse, StringComparison.Ordinal))
        {
            context.Terminal.Write($"Saved {Sanitizer.Clean(requestedDefault)} for future use. AG1S_PROVIDER still controls new chats. Clear that setting and restart the background service to use the saved default.\n");
        }

        return ExitCodes.Success;
    }

    private static Option<string?> SessionOption(string description) => new("--session") { Description = description };

    /// <summary>Runs <paramref name="run"/> with the session the option names, or none; a value that is not a session id is a usage error.</summary>
    private static Task<int> WithSessionAsync(CliContext context, string? text, Func<SessionId?, Task<int>> run)
    {
        if (text is null)
        {
            return run(null);
        }

        if (!SessionId.TryParse(text, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return run(session);
    }
}
