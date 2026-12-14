using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of Models → Backends: the tested build AG1 Sharp downloaded (the default), the owner's own tuned build with a
/// model pinned to it, and an older folder whose <c>llama-server.exe</c> is gone; a llama.cpp download at a third. The answers keep what
/// is changed (a name, a description, the default, a removal, a folder added), as the Host does, and say it in the Host's words.
/// <see cref="LocalModelSamples"/> keeps answering everything else; its download list gains the llama.cpp download.
/// </summary>
public static class BackendSamples
{
    /// <summary>The backends, newest first.</summary>
    public static IReadOnlyList<BackendBody> Backends { get; } =
    [
        LocalModelSamples.Backends.Backends[0],
        LocalModelSamples.Backends.Backends[1],
        new BackendBody("vulkan-old", "Vulkan test build", @"D:\tools\llama-vulkan", Owned: false, Present: false, IsDefault: false, PinnedModels: [], AddedUtc: new DateTimeOffset(2026, 10, 2, 18, 0, 0, TimeSpan.Zero), Version: "b5880", Flavour: "Vulkan"),
    ];

    /// <summary>The llama.cpp download in progress.</summary>
    public static DownloadBody Downloading { get; } = new("dl-llama", "llamacpp", "llama.cpp b12688 (CUDA 12)", DownloadStages.Downloading, 204_000_000, 38_600_000, 1, 2, BytesTotal: 612_000_000, SecondsLeft: 11);

    /// <summary>Gives <paramref name="calls"/> the answers of the backends page, over those of <see cref="LocalModelSamples"/>.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var state = new List<BackendBody>(Backends);
        var gate = new Lock();
        BackendListBody List(string? message = null)
        {
            lock (gate)
            {
                return new BackendListBody([.. state], state.FirstOrDefault(static backend => backend.IsDefault)?.Id, message);
            }
        }

        BackendListBody Change(string id, Func<BackendBody, BackendBody> change, Func<BackendBody, string> words)
        {
            lock (gate)
            {
                int at = state.FindIndex(backend => string.Equals(backend.Id, id, StringComparison.Ordinal));
                if (at < 0)
                {
                    throw new HostCallException("AG1-LOCAL-002", "That backend is not in the list");
                }

                state[at] = change(state[at]);
                return List(words(state[at]));
            }
        }

        BackendListBody Remove(BackendRemoveBody body)
        {
            lock (gate)
            {
                BackendBody backend = state.FirstOrDefault(one => string.Equals(one.Id, body.Id, StringComparison.Ordinal)) ?? throw new HostCallException("AG1-LOCAL-002", "That backend is not in the list");
                if (backend.PinnedModels.Count > 0 && !body.Force)
                {
                    return List(backend.Name + " was not removed: " + BackendRow.Names(backend.PinnedModels) + " is pinned to it.");
                }

                _ = state.Remove(backend);
                if (backend.IsDefault && state.Count > 0)
                {
                    state[^1] = state[^1] with { IsDefault = true };
                }

                string after = backend.PinnedModels.Count > 0 ? " " + BackendRow.Names(backend.PinnedModels) + " now uses the default." : string.Empty;
                return List(backend.Owned ? backend.Name + " was removed and its folder deleted." + after : backend.Name + " was removed from the list; its folder " + backend.Folder + " was left as it is." + after);
            }
        }

        BackendListBody Add(BackendAddBody body)
        {
            lock (gate)
            {
                string folder = body.Path.EndsWith("llama-server.exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(body.Path) ?? body.Path : body.Path;
                var added = new BackendBody("added-" + state.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "llama.cpp b6200 (CPU)", folder, Owned: false, Present: true, IsDefault: state.Count == 0, PinnedModels: [], AddedUtc: new DateTimeOffset(2026, 12, 3, 22, 0, 0, TimeSpan.Zero), Version: "b6200", Flavour: "CPU");
                state.Insert(0, added);
                return List(added.Name + " was added; its folder is used where it is.");
            }
        }

        _ = calls
            .On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => List())
            .On<BackendChangeBody, BackendListBody>(LocalMethods.BackendRename, body => Change(body.Id, backend => backend with { Name = body.Text ?? backend.Name }, backend => "The backend is now called " + backend.Name + "."))
            .On<BackendChangeBody, BackendListBody>(LocalMethods.BackendDescribe, body => Change(body.Id, backend => backend with { Description = string.IsNullOrWhiteSpace(body.Text) ? null : body.Text }, backend => backend.Name + (backend.Description is null ? " has no description now." : " is described.")))
            .On<BackendChangeBody, BackendListBody>(LocalMethods.BackendSetDefault, body =>
            {
                lock (gate)
                {
                    for (int at = 0; at < state.Count; at++)
                    {
                        state[at] = state[at] with { IsDefault = string.Equals(state[at].Id, body.Id, StringComparison.Ordinal) };
                    }
                }

                return Change(body.Id, static backend => backend, static backend => backend.Name + " is the default now; models pinned to another backend keep theirs.");
            })
            .On<BackendRemoveBody, BackendListBody>(LocalMethods.BackendRemove, Remove)
            .On<BackendAddBody, BackendListBody>(LocalMethods.BackendAdd, Add);
        InstallDownloads(calls);
    }

    /// <summary>The llama.cpp download's answers, and the download list with both downloads; pausing and resuming answer by id.</summary>
    private static void InstallDownloads(SampleSettingsCalls calls)
    {
        _ = calls
            .On<LlamaRequestBody, DownloadBody>(LocalMethods.LlamaDownload, body => body.Latest
                ? Downloading with { Stage = DownloadStages.Resolving, BytesDone = 0, BytesPerSecond = 0, SecondsLeft = null }
                : Downloading with { Id = "dl-llama-tested", Title = "llama.cpp b12606 (CUDA 12)", Stage = DownloadStages.Resolving, BytesDone = 0, BytesPerSecond = 0, SecondsLeft = null, BytesTotal = 598_000_000 })
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([LocalModelSamples.Downloading, Downloading]))
            .On<DownloadRefBody, DownloadBody>(LocalMethods.DownloadCancel, body => Find(body.Id) with { Stage = DownloadStages.Stopped, BytesPerSecond = 0, SecondsLeft = null, Resumable = true })
            .On<DownloadRefBody, DownloadBody>(LocalMethods.DownloadResume, body => Find(body.Id));
    }

    /// <summary>A scripted download by its id: the model's of <see cref="LocalModelSamples"/>, or the llama.cpp one.</summary>
    private static DownloadBody Find(string id) =>
        string.Equals(id, LocalModelSamples.Downloading.Id, StringComparison.Ordinal) ? LocalModelSamples.Downloading
        : string.Equals(id, Downloading.Id, StringComparison.Ordinal) ? Downloading
        : Downloading with { Id = id, Title = "llama.cpp b12606 (CUDA 12)" };
}
