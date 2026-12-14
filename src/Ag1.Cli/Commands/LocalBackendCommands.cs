using System.CommandLine;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s local backends</c>: the llama.cpp builds side by side, each with its name, description, version and build, which is the
/// default, and the models pinned to each; and a backend started by its own command (Strata's launcher, say), shown with that command.
/// </summary>
internal static class LocalBackendCommands
{
    public static Command Create(CliContext context)
    {
        var backends = new Command("backends", "List the llama.cpp builds, side by side.");
        backends.SetAction((_, token) => LocalModelCommands.Call<EmptyBody, BackendListBody>(context, LocalMethods.BackendList, new EmptyBody(), body => Write(context, body), token));

        var folder = new Argument<string>("folder") { Description = "The folder that holds llama-server.exe." };
        var name = new Option<string?>("--name") { Description = "Its name." };
        var description = new Option<string?>("--description") { Description = "A short description." };
        var add = new Command("add", "Add a llama.cpp folder you have. It is used where it is, never copied.") { folder, name, description };
        add.SetAction((parsed, token) => LocalModelCommands.Call<BackendAddBody, BackendListBody>(context, LocalMethods.BackendAdd, new BackendAddBody(LocalModelCommands.Full(parsed.GetValue(folder)!), parsed.GetValue(name), parsed.GetValue(description)), body => Write(context, body), token));
        backends.Subcommands.Add(add);
        backends.Subcommands.Add(AddCommand(context));
        backends.Subcommands.Add(WithText(context, "rename", "Name a backend.", "name", LocalMethods.BackendRename));
        backends.Subcommands.Add(WithText(context, "describe", "Describe a backend in a few words; an empty text removes the description.", "text", LocalMethods.BackendDescribe));

        var defaultId = new Argument<string>("id") { Description = "The backend's id." };
        var makeDefault = new Command("default", "Make a backend the default. Models pinned to another keep theirs.") { defaultId };
        makeDefault.SetAction((parsed, token) => LocalModelCommands.Call<BackendChangeBody, BackendListBody>(context, LocalMethods.BackendSetDefault, new BackendChangeBody(parsed.GetValue(defaultId)!), body => Write(context, body), token));
        backends.Subcommands.Add(makeDefault);

        var removeId = new Argument<string>("id") { Description = "The backend's id." };
        var force = new Option<bool>("--force") { Description = "Remove it although models are pinned to it; they then use the default." };
        var remove = new Command("remove", "Remove a backend. A downloaded one's folder is deleted; a folder you added is left as it is.") { removeId, force };
        remove.SetAction((parsed, token) => LocalModelCommands.Call<BackendRemoveBody, BackendListBody>(context, LocalMethods.BackendRemove, new BackendRemoveBody(parsed.GetValue(removeId)!, parsed.GetValue(force)), body => Write(context, body), token));
        backends.Subcommands.Add(remove);
        return backends;
    }

    /// <summary>
    /// <c>add-command</c>: a backend started by its own program and arguments instead of a llama.cpp folder. The desktop runs it with
    /// your rights when the local server does not answer; a model's llama.cpp settings are not passed to it.
    /// </summary>
    private static Command AddCommand(CliContext context)
    {
        var program = new Argument<string>("program") { Description = "The program that starts the server, such as pwsh.exe." };
        var arguments = new Option<string?>("--arguments") { Description = "Its arguments, passed exactly as written." };
        var name = new Option<string?>("--name") { Description = "Its name." };
        var description = new Option<string?>("--description") { Description = "A short description." };
        var command = new Command("add-command", "Add a backend started by its own command, such as Strata's launcher. It runs with your rights; a model's llama.cpp settings are not passed to it.") { program, arguments, name, description };
        command.SetAction((parsed, token) => LocalModelCommands.Call<BackendCommandBody, BackendListBody>(context, LocalMethods.BackendAddCommand, new BackendCommandBody(LocalModelCommands.Full(parsed.GetValue(program)!), parsed.GetValue(arguments), parsed.GetValue(name), parsed.GetValue(description)), body => Write(context, body), token));
        return command;
    }

    private static Command WithText(CliContext context, string name, string summary, string what, string method)
    {
        var id = new Argument<string>("id") { Description = "The backend's id." };
        var text = new Argument<string>(what) { Description = "The new " + what + "." };
        var command = new Command(name, summary) { id, text };
        command.SetAction((parsed, token) => LocalModelCommands.Call<BackendChangeBody, BackendListBody>(context, method, new BackendChangeBody(parsed.GetValue(id)!, parsed.GetValue(text)), body => Write(context, body), token));
        return command;
    }

    private static void Write(CliContext context, BackendListBody listed)
    {
        if (listed.Message is { } message)
        {
            context.Terminal.Write(message + "\n");
        }

        if (listed.Backends.Count == 0)
        {
            context.Terminal.Write("No backend yet. Download llama.cpp with:  ag1s local download llamacpp   or add yours with:  ag1s local backends add <folder>   or one with its own command:  ag1s local backends add-command <program> --arguments \"...\"\n");
            return;
        }

        foreach (BackendBody backend in listed.Backends)
        {
            if (backend.HasCommand)
            {
                context.Terminal.Write($"{(backend.IsDefault ? "*" : " ")} {backend.Id,-3} {backend.Name}  (starts with its own command; llama.cpp settings are not passed to it){(backend.Present ? string.Empty : "  [its program is missing]")}\n");
                context.Terminal.Write($"      Command: \"{backend.Program}\"{(string.IsNullOrEmpty(backend.Arguments) ? string.Empty : " " + backend.Arguments)}\n");
                Details(context, backend);
                continue;
            }

            string facts = string.Join(", ", new[] { backend.Flavour, backend.Version ?? "version not known", backend.Owned ? "downloaded" : "yours, used where it is" }.OfType<string>());
            context.Terminal.Write($"{(backend.IsDefault ? "*" : " ")} {backend.Id,-3} {backend.Name}  ({facts}){(backend.Present ? string.Empty : "  [its llama-server.exe is missing]")}\n");
            context.Terminal.Write($"      {backend.Folder}\n");
            Details(context, backend);
        }

        context.Terminal.Write("* is the default.\n");
    }

    private static void Details(CliContext context, BackendBody backend)
    {
        if (backend.Description is { } text)
        {
            context.Terminal.Write($"      {text}\n");
        }

        if (backend.PinnedModels.Count > 0)
        {
            context.Terminal.Write($"      Pinned: {string.Join(", ", backend.PinnedModels)}\n");
        }
    }
}
