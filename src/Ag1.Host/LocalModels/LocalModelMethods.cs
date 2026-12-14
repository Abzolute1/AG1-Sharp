using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels;

/// <summary>
/// Answers the <see cref="LocalMethods"/> (owner's decisions of 2026-12-03). The router has already refused an owner-only method to an
/// automation connection. The work that reads files or hashes them runs on a worker thread, so the pipe keeps answering.
/// </summary>
internal sealed class LocalModelMethods(LocalModelService local)
{
    /// <summary>Answers one request with the body of its response.</summary>
    public async Task<JsonElement> DispatchAsync(string method, Envelope request, CancellationToken cancellationToken)
    {
        switch (method)
        {
            case LocalMethods.DownloadCancel:
                return IpcBody.Encode(await local.Downloads.CancelAsync(IpcBody.Decode<DownloadRefBody>(request.Body).Id).ConfigureAwait(false));
            case LocalMethods.LlamaPlan:
                return IpcBody.Encode(await local.Llama.PlanAsync(IpcBody.Decode<LlamaRequestBody>(request.Body), cancellationToken).ConfigureAwait(false));
            case LocalMethods.LlamaDownload:
                local.EnsureImported();
                return IpcBody.Encode(await local.Llama.DownloadAsync(IpcBody.Decode<LlamaRequestBody>(request.Body), cancellationToken).ConfigureAwait(false));
            case LocalMethods.HuggingFaceResolve:
                return IpcBody.Encode(await local.HuggingFace.ResolveAsync(IpcBody.Decode<HuggingFaceRefBody>(request.Body).Reference, cancellationToken).ConfigureAwait(false));
            case LocalMethods.HuggingFaceDownload:
                local.EnsureImported();
                return IpcBody.Encode(await local.HuggingFace.DownloadAsync(IpcBody.Decode<HuggingFaceDownloadBody>(request.Body), cancellationToken).ConfigureAwait(false));
            case LocalMethods.DownloadDiscard:
                return IpcBody.Encode(new DownloadListBody(await local.Downloads.DiscardAsync(IpcBody.Decode<DownloadRefBody>(request.Body).Id).ConfigureAwait(false)));
            default:
                return await Run(() => Answer(method, request), cancellationToken).ConfigureAwait(false);
        }
    }

    private JsonElement Answer(string method, Envelope request)
    {
        local.EnsureImported();
        if (method is not (LocalMethods.ModelList or LocalMethods.ModelShow or LocalMethods.Machine or LocalMethods.SettingsRead or LocalMethods.BackendList or LocalMethods.DownloadList or LocalMethods.HuggingFaceCatalog))
        {
            // The model the server would start may be another one now.
            local.Changed();
        }

        return method switch
        {
            LocalMethods.ModelList => IpcBody.Encode(local.Library.List()),
            LocalMethods.ModelAdd => IpcBody.Encode(local.Library.Add(IpcBody.Decode<LocalPathBody>(request.Body).Path)),
            LocalMethods.StartSet => IpcBody.Encode(local.Library.ChooseStart(IpcBody.Decode<LocalStartSetBody>(request.Body).Id)),
            LocalMethods.ModelRemove => IpcBody.Encode(local.Library.Remove(IpcBody.Decode<LocalModelRefBody>(request.Body).Id)),
            LocalMethods.ModelScan => IpcBody.Encode(local.Library.Scan(IpcBody.Decode<LocalPathBody>(request.Body).Path)),
            LocalMethods.FolderRemove => IpcBody.Encode(local.Library.ForgetFolder(IpcBody.Decode<LocalPathBody>(request.Body).Path)),
            LocalMethods.ModelShow => IpcBody.Encode(local.Library.Show(IpcBody.Decode<LocalModelRefBody>(request.Body).Id)),
            LocalMethods.Machine => IpcBody.Encode(local.Library.Machine()),
            LocalMethods.SettingsRead => IpcBody.Encode(local.Settings.Read(IpcBody.Decode<LocalModelRefBody>(request.Body).Id)),
            LocalMethods.SettingsWrite => IpcBody.Encode(local.Settings.Write(IpcBody.Decode<LocalSettingsWriteBody>(request.Body))),
            LocalMethods.SettingsReset => IpcBody.Encode(local.Settings.Reset(IpcBody.Decode<LocalModelRefBody>(request.Body).Id)),
            LocalMethods.BackendList => IpcBody.Encode(local.Backends.List()),
            LocalMethods.BackendAdd => IpcBody.Encode(local.Backends.Add(IpcBody.Decode<BackendAddBody>(request.Body))),
            LocalMethods.BackendAddCommand => IpcBody.Encode(local.Backends.AddCommand(IpcBody.Decode<BackendCommandBody>(request.Body))),
            LocalMethods.BackendRename => IpcBody.Encode(local.Backends.Rename(IpcBody.Decode<BackendChangeBody>(request.Body))),
            LocalMethods.BackendDescribe => IpcBody.Encode(local.Backends.Describe(IpcBody.Decode<BackendChangeBody>(request.Body))),
            LocalMethods.BackendRemove => IpcBody.Encode(local.Backends.Remove(IpcBody.Decode<BackendRemoveBody>(request.Body))),
            LocalMethods.BackendSetDefault => IpcBody.Encode(local.Backends.SetDefault(IpcBody.Decode<BackendChangeBody>(request.Body))),
            LocalMethods.DownloadList => IpcBody.Encode(new DownloadListBody(local.Downloads.List())),
            LocalMethods.HuggingFaceCatalog => IpcBody.Encode(local.HuggingFace.Catalog()),
            LocalMethods.DownloadResume => IpcBody.Encode(local.Downloads.Resume(IpcBody.Decode<DownloadRefBody>(request.Body).Id)),
            _ => throw new Ag1Exception(ErrorCodes.MethodUnavailable, $"'{method}' is not available in this build."),
        };
    }

    private static Task<JsonElement> Run(Func<JsonElement> work, CancellationToken cancellationToken) => Task.Run(work, cancellationToken);
}
