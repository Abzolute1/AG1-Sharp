using System.CommandLine;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s local download</c>: llama.cpp from its official repository and models from Hugging Face, each followed on one progress line
/// with its speed and the time left; and the downloads the Host knows of, stopped, resumed or discarded.
/// </summary>
internal static class LocalDownloadCommands
{
    public static Command Create(CliContext context)
    {
        var download = new Command("download", "Download llama.cpp or a model, or list the downloads.");
        download.SetAction((_, token) => LocalModelCommands.Call<EmptyBody, DownloadListBody>(context, LocalMethods.DownloadList, new EmptyBody(), body => Write(context, body), token));
        download.Subcommands.Add(Llama(context));
        download.Subcommands.Add(Model(context));
        var recommended = new Command("models", "List the recommended models, with whether each fits this PC.");
        recommended.SetAction((_, token) => LocalModelCommands.Call<EmptyBody, HuggingFaceCatalogBody>(context, LocalMethods.HuggingFaceCatalog, new EmptyBody(), body => Write(context, body), token));
        download.Subcommands.Add(recommended);
        download.Subcommands.Add(WithId(context, "watch", "Follow a download until it ends.", null));
        download.Subcommands.Add(WithId(context, "cancel", "Stop a download, keeping what it fetched.", LocalMethods.DownloadCancel));
        download.Subcommands.Add(WithId(context, "resume", "Resume a stopped download from where it stopped, and follow it.", LocalMethods.DownloadResume));
        download.Subcommands.Add(WithId(context, "discard", "Forget a download that is not running and delete what it fetched.", LocalMethods.DownloadDiscard));
        return download;
    }

    private static Command Llama(CliContext context)
    {
        var latest = new Option<bool>("--latest") { Description = "Take the newest build on GitHub instead of the tested one." };
        var plan = new Option<bool>("--plan") { Description = "Only say what would be downloaded, and why." };
        var name = new Option<string?>("--name") { Description = "A name for the new backend." };
        var description = new Option<string?>("--description") { Description = "A short description for the new backend." };
        var command = new Command("llamacpp", "Download llama.cpp for this PC from its official repository into a new backend. Earlier ones are kept.") { latest, plan, name, description };
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            var request = new LlamaRequestBody(parsed.GetValue(latest), parsed.GetValue(name), parsed.GetValue(description));
            LlamaPlanBody chosen = await link.CallAsync<LlamaRequestBody, LlamaPlanBody>(LocalMethods.LlamaPlan, request, token).ConfigureAwait(false);
            context.Terminal.Write($"llama.cpp {chosen.Tag} ({(chosen.Tested ? "the tested build" : "the newest build")}), {chosen.Flavour}: {chosen.Reason}\n");
            context.Terminal.Write($"{chosen.Files.Count} {(chosen.Files.Count == 1 ? "file" : "files")}, {LocalText.Size(chosen.Bytes)}: {string.Join(", ", chosen.Files)}\n");
            return parsed.GetValue(plan) ? ExitCodes.Success : await StartAsync(context, link, LocalMethods.LlamaDownload, request, token).ConfigureAwait(false);
        }, token));
        return command;
    }

    private static Command Model(CliContext context)
    {
        var what = new Argument<string>("model") { Description = "A recommended model's id, a Hugging Face link, or owner/name/file.gguf." };
        var folder = new Option<string?>("--folder") { Description = "Where to put it; the models folder when left out." };
        var command = new Command("model", "Download a model from Hugging Face into the models folder and add it to your models.") { what, folder };
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            string named = parsed.GetValue(what)!;
            bool reference = named.Contains('/', StringComparison.Ordinal);
            var request = new HuggingFaceDownloadBody(reference ? null : named, reference ? named : null, parsed.GetValue(folder) is { } chosen ? LocalModelCommands.Full(chosen) : null);
            return await StartAsync(context, link, LocalMethods.HuggingFaceDownload, request, token).ConfigureAwait(false);
        }, token));
        return command;
    }

    private static Command WithId(CliContext context, string name, string summary, string? method)
    {
        var id = new Argument<string>("id") { Description = "The download's id, as 'ag1s local download' lists it." };
        var command = new Command(name, summary) { id };
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            string chosen = parsed.GetValue(id)!;
            switch (method)
            {
                case LocalMethods.DownloadDiscard:
                    Write(context, await link.CallAsync<DownloadRefBody, DownloadListBody>(method, new DownloadRefBody(chosen), token).ConfigureAwait(false));
                    return ExitCodes.Success;
                case LocalMethods.DownloadCancel:
                    DownloadBody stopped = await link.CallAsync<DownloadRefBody, DownloadBody>(method, new DownloadRefBody(chosen), token).ConfigureAwait(false);
                    context.Terminal.Write($"{stopped.Title}: {LocalText.Stage(stopped.Stage)}. {stopped.Reason}\n");
                    return ExitCodes.Success;
                case LocalMethods.DownloadResume:
                    return await StartAsync(context, link, method, new DownloadRefBody(chosen), token).ConfigureAwait(false);
                default:
                    await DownloadWatch.SubscribeAsync(link, token).ConfigureAwait(false);
                    DownloadListBody all = await link.CallAsync<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, new EmptyBody(), token).ConfigureAwait(false);
                    DownloadBody? found = all.Downloads.FirstOrDefault(download => string.Equals(download.Id, chosen, StringComparison.Ordinal));
                    if (found is null)
                    {
                        context.Terminal.WriteError($"ag1s: there is no download '{chosen}'. 'ag1s local download' lists them.");
                        return ExitCodes.Failure;
                    }

                    return await DownloadWatch.FollowAsync(context, link, found, token).ConfigureAwait(false);
            }
        }, token));
        return command;
    }

    /// <summary>Starts a download with <paramref name="method"/> and follows it, the stream of reports opened first.</summary>
    private static async Task<int> StartAsync<TRequest>(CliContext context, HostLink link, string method, TRequest request, CancellationToken cancellationToken)
        where TRequest : class
    {
        await DownloadWatch.SubscribeAsync(link, cancellationToken).ConfigureAwait(false);
        DownloadBody started = await link.CallAsync<TRequest, DownloadBody>(method, request, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"{started.Title} (download {started.Id})\n");
        return await DownloadWatch.FollowAsync(context, link, started, cancellationToken).ConfigureAwait(false);
    }

    private static void Write(CliContext context, DownloadListBody listed)
    {
        if (listed.Downloads.Count == 0)
        {
            context.Terminal.Write("No downloads. Get llama.cpp with:  ag1s local download llamacpp   or a model with:  ag1s local download models\n");
            return;
        }

        foreach (DownloadBody download in listed.Downloads)
        {
            context.Terminal.Write($"{download.Id,-4} {download.Title}\n     {LocalText.Progress(download, 160)}{(download.Reason is { } reason ? "\n     " + reason : string.Empty)}\n");
        }
    }

    private static void Write(CliContext context, HuggingFaceCatalogBody catalog)
    {
        foreach (HuggingFaceModelBody model in catalog.Models)
        {
            context.Terminal.Write($"{model.Id,-20} {model.Title}  {model.Quantisation}  {LocalText.Size(model.Bytes)}  {model.Licence}  by {model.Publisher}{(model.InLibrary ? "  [downloaded]" : string.Empty)}\n");
            context.Terminal.Write($"{string.Empty,21}{model.Summary}\n{string.Empty,21}{model.Fit.Words}\n");
        }

        context.Terminal.Write($"Models go to {catalog.Folder}. Download one with:  ag1s local download model <id>\n");
    }
}
