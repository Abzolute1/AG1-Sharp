using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>Completes a model download: the verified file, where it was fetched to, joins the library.</summary>
internal sealed class ModelFinisher(ModelLibrary library) : IDownloadFinisher
{
    /// <summary>The kind of download it completes.</summary>
    public const string Kind = "model";

    /// <inheritdoc />
    public Task<DownloadOutcome> FinishAsync(DownloadRecord record, Action<string> stage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        try
        {
            LibraryModel model = library.Add(record.Files[0].Destination, "downloaded");
            return Task.FromResult(new DownloadOutcome(model.Entry.Path, $"{model.Facts?.Name ?? record.Title} is in the library: {model.Entry.Path}."));
        }
        catch (Ag1Exception unreadable)
        {
            throw new DownloadFailure($"The file was fetched and verified but cannot be used as a model: {unreadable.Message}", resumable: false, unreadable);
        }
    }
}
