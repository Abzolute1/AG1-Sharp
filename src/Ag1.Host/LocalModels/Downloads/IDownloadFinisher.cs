namespace Ag1.Host.LocalModels.Downloads;

/// <summary>What completes a download of one kind once its files are fetched and verified: unpacking a build, adding a model.</summary>
internal interface IDownloadFinisher
{
    /// <summary>Completes <paramref name="record"/>; what it made, by its id and in words. <paramref name="stage"/> names a stage of its own, such as unpacking.</summary>
    /// <exception cref="DownloadFailure">It could not be completed.</exception>
    Task<DownloadOutcome> FinishAsync(DownloadRecord record, Action<string> stage, CancellationToken cancellationToken);
}
