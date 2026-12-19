using Ag1.Contracts.Ipc;

namespace Ag1.Host.LocalModels.Downloads;

/// <summary>Downloads as the wire carries them.</summary>
internal static class DownloadBodies
{
    /// <summary>A download with the numbers given.</summary>
    public static DownloadBody Body(DownloadRecord record, long done, double speed, double? secondsLeft, int fileIndex, long? total)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new DownloadBody(
            record.Id,
            record.Kind,
            record.Title,
            record.Stage,
            done,
            Math.Round(speed, 1),
            Math.Clamp(fileIndex, 1, Math.Max(1, record.Files.Count)),
            record.Files.Count,
            total,
            secondsLeft,
            record.Reason,
            record.Result,
            record.Resumable && record.Stage is DownloadStages.Stopped or DownloadStages.Failed);
    }

    /// <summary>A download that is not running, its bytes read from what is on disk.</summary>
    public static DownloadBody Resting(DownloadRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        long done = record.Files.Sum(static file => file.Done ? file.Bytes ?? Length(file.Destination) : file.CreatedByDownload is false ? 0 : Length(file.PartPath()));
        long? total = record.Files.All(static file => file.Bytes is not null) ? record.Files.Sum(static file => file.Bytes!.Value) : null;
        int current = record.Files.TakeWhile(static file => file.Done).Count() + 1;
        return Body(record, done, 0, null, current, total);
    }

    private static long Length(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;
}
