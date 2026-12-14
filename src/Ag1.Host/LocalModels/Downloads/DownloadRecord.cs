namespace Ag1.Host.LocalModels.Downloads;

/// <summary>One download as the Host keeps it in <c>local\downloads.json</c>, so a restart finds it.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind"><c>llamacpp</c> or <c>model</c>: which finisher completes it.</param>
/// <param name="Title">What it fetches, for a person.</param>
/// <param name="Target">What it makes: two downloads of the same target never run at once.</param>
/// <param name="Stage">One of <see cref="Contracts.Ipc.DownloadStages"/>.</param>
/// <param name="Files">Its files, in order.</param>
/// <param name="Hosts">The hosts its links and their redirects may lead to: a name, or <c>.suffix</c> for any name under it.</param>
/// <param name="ExtraBytes">The free space its finishing needs beyond its files, such as unpacking.</param>
/// <param name="Details">What its finisher needs, by name.</param>
/// <param name="CreatedUtc">When it was asked for.</param>
/// <param name="Reason">Why it failed or stopped, or once ready what it made, in words; null otherwise.</param>
/// <param name="Result">What it made once ready: the model's file or the backend's id.</param>
/// <param name="Resumable">Whether a resume can continue it from what was kept.</param>
internal sealed record DownloadRecord(
    string Id,
    string Kind,
    string Title,
    string Target,
    string Stage,
    IReadOnlyList<DownloadFile> Files,
    IReadOnlyList<string> Hosts,
    long ExtraBytes,
    IReadOnlyDictionary<string, string> Details,
    DateTimeOffset CreatedUtc,
    string? Reason = null,
    string? Result = null,
    bool Resumable = false);
