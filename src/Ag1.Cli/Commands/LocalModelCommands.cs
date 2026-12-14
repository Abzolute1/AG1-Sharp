using System.CommandLine;
using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s local models</c> and <c>ag1s local spec</c> (local models of 2026-12-03): the model files used where they lie, whether each
/// fits this PC and why, and each model's settings with what every one does.
/// </summary>
internal static class LocalModelCommands
{
    public static Command Models(CliContext context)
    {
        var models = new Command("models", "List your local models, with whether each fits this PC.");
        models.SetAction((_, token) => ListAsync(context, token));
        var file = new Argument<string>("file") { Description = "The .gguf file, used where it is." };
        var add = new Command("add", "Add a model file. It is used where it is, never copied or moved.") { file };
        add.SetAction((parsed, token) => Call<LocalPathBody, LocalModelBody>(context, LocalMethods.ModelAdd, new LocalPathBody(Full(parsed.GetValue(file)!)), body => Write(context, body), token));
        var folder = new Argument<string?>("folder") { Description = "A folder to watch for models; leave it out to look through the watched ones again.", Arity = ArgumentArity.ZeroOrOne };
        var scan = new Command("scan", "Watch a folder for models and add the ones it holds.") { folder };
        scan.SetAction((parsed, token) => Call<LocalPathBody, LocalModelListBody>(context, LocalMethods.ModelScan, new LocalPathBody(parsed.GetValue(folder) is { } named ? Full(named) : null), body => Write(context, body), token));
        models.Subcommands.Add(add);
        models.Subcommands.Add(scan);
        var removed = new Argument<string>("id") { Description = "The model's id, as 'ag1s local models' lists it." };
        var remove = new Command("remove", "Forget a model. Its file is not touched and its settings are kept.") { removed };
        remove.SetAction((parsed, token) => Call<LocalModelRefBody, LocalModelListBody>(context, LocalMethods.ModelRemove, new LocalModelRefBody(parsed.GetValue(removed)!), body => Write(context, body), token));
        var shown = new Argument<string>("id") { Description = "The model's id, as 'ag1s local models' lists it." };
        var show = new Command("show", "Show everything about a model and how it fits this PC.") { shown };
        show.SetAction((parsed, token) => Call<LocalModelRefBody, LocalModelDetailBody>(context, LocalMethods.ModelShow, new LocalModelRefBody(parsed.GetValue(shown)!), body => Show(context, body), token));
        var used = new Argument<string>("id") { Description = "The model's id, as 'ag1s local models' lists it." };
        var use = new Command("use", "Start the local server with this model from now on. A server already running keeps its model until it starts again.") { used };
        use.SetAction((parsed, token) => Call<LocalStartSetBody, LocalModelListBody>(context, LocalMethods.StartSet, new LocalStartSetBody(parsed.GetValue(used)!), body => Write(context, body), token));
        models.Subcommands.Add(remove);
        models.Subcommands.Add(show);
        models.Subcommands.Add(use);
        models.Subcommands.Add(LocalSettingsCommand.Create(context));
        return models;
    }

    public static Command Spec(CliContext context)
    {
        var spec = new Command("spec", "Show what this PC has for running a model.");
        spec.SetAction((_, token) => Call<EmptyBody, MachineBody>(context, LocalMethods.Machine, new EmptyBody(), body => Machine(context, body), token));
        return spec;
    }

    /// <summary>Sends one request and writes its answer.</summary>
    internal static Task<int> Call<TRequest, TResponse>(CliContext context, string method, TRequest request, Action<TResponse> write, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class =>
        Admin.WithHostAsync(context, start: true, async link =>
        {
            write(await link.CallAsync<TRequest, TResponse>(method, request, cancellationToken).ConfigureAwait(false));
            return ExitCodes.Success;
        }, cancellationToken);

    /// <summary>A path as the Host takes it: full.</summary>
    internal static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static Task<int> ListAsync(CliContext context, CancellationToken cancellationToken) =>
        Call<EmptyBody, LocalModelListBody>(context, LocalMethods.ModelList, new EmptyBody(), body => Write(context, body), cancellationToken);

    private static void Write(CliContext context, LocalModelListBody listed)
    {
        Machine(context, listed.Machine);
        if (listed.Models.Count == 0)
        {
            context.Terminal.Write("No local models yet. Add a .gguf file with:  ag1s local models add <file>   or watch a folder with:  ag1s local models scan <folder>\n");
            return;
        }

        // The model the local server starts with is marked, as 'ag1s local backends' marks the default (D-P8-97); the id stays the first word after the mark.
        LocalStartBody? start = listed.Start;
        foreach (LocalModelBody model in listed.Models)
        {
            Write(context, model, start is null ? string.Empty : string.Equals(model.Id, start.Id, StringComparison.Ordinal) ? "* " : "  ");
        }

        if (start is not null)
        {
            context.Terminal.Write(start.Id is null ? "None of these models can start the local server now.\n" : "* starts with the local server. Choose another with:  ag1s local models use <id>\n");
            if (start.Why is { } why && listed.Models.FirstOrDefault(model => string.Equals(model.Id, start.ChosenId, StringComparison.Ordinal)) is { } chosen)
            {
                context.Terminal.Write($"You chose {chosen.Name}, but it cannot start now: {why}.\n");
            }
        }

        if (listed.Folders.Count > 0)
        {
            context.Terminal.Write("Watched folders: " + string.Join("; ", listed.Folders) + "\n");
        }
    }

    private static void Write(CliContext context, LocalModelBody model, string mark = "")
    {
        string facts = string.Join("  ", new[] { model.SizeLabel, model.Quantisation, LocalText.Size(model.Bytes) }.Where(static part => part is not null));
        context.Terminal.Write($"{mark}{model.Id}  {model.Name}  {facts}\n");
        string line = model.Problem ?? model.Fit?.Words ?? string.Empty;
        context.Terminal.Write($"{string.Empty.PadRight(mark.Length + 18)}{line}\n");
    }

    private static void Show(CliContext context, LocalModelDetailBody detail)
    {
        LocalModelBody model = detail.Model;
        Row(context, "Name", model.Name);
        Row(context, "Id", model.Id);
        Row(context, "File", model.Parts.Count > 1 ? $"{model.Path} and {model.Parts.Count - 1} more parts" : model.Path);
        Row(context, "Size", LocalText.Size(model.Bytes));
        Row(context, "Architecture", model.Architecture);
        Row(context, "Parameters", model.Parameters is { } count ? $"{model.SizeLabel} ({count.ToString("N0", CultureInfo.InvariantCulture)})" : model.SizeLabel);
        Row(context, "Quantisation", model.Quantisation);
        Row(context, "Trained context", model.TrainedContext?.ToString("N0", CultureInfo.InvariantCulture) + " tokens");
        Row(context, "Chat template", model.ChatTemplate ? "in the file" : "none in the file");
        Row(context, "Experts", model.Experts);
        Row(context, "Vision", model.Projector is null ? null : "sees images, with " + model.Projector);
        Row(context, "Backend", model.BackendId ?? "the default");
        Row(context, "Problem", model.Problem);
        Row(context, "Suggested", model.Fit?.Words);
        Row(context, "Your settings", detail.Own?.Words);
    }

    private static void Machine(CliContext context, MachineBody machine)
    {
        string gpu = machine.GpuUsed is { } used ? $"{used} ({LocalText.Size(machine.Gpus.FirstOrDefault(one => string.Equals(one.Name, used, StringComparison.Ordinal))?.DedicatedBytes ?? 0)}, {LocalText.Size(machine.GpuUsableBytes)} for a model)" : "no graphics card a model can use";
        context.Terminal.Write($"This PC: {gpu}; {LocalText.Size(machine.RamBytes)} of memory ({LocalText.Size(machine.RamUsableBytes)} for a model); {machine.CpuName ?? "a processor"} with {machine.PhysicalCores} cores.\n");
    }

    private static void Row(CliContext context, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !string.Equals(value, " tokens", StringComparison.Ordinal))
        {
            context.Terminal.Write($"{label,-16}{value}\n");
        }
    }
}
