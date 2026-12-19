using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels.Downloads;

/// <summary>
/// One run of a download, from where it stands to ready, stopped or failed: the free space first, then each file fetched (resumed),
/// verified where its source publishes a checksum, and moved into place only then, so a file at its destination is always a whole and
/// checked one; then its finisher. A file whose source publishes no checksum is checked by its size.
/// </summary>
internal sealed class DownloadJob(DownloadFetcher fetcher, IDownloadFinisher finisher, Func<string, long> freeSpace, DownloadLive live, Action<DownloadRecord> save, Action publish)
{
    /// <summary>Space kept free beyond what a download needs.</summary>
    public const long Margin = 512L << 20;

    // Recheck long transfers as other applications consume space. Bound the unmeasured
    // part of a stream even when the server did not send a content length.
    private const long CheckInterval = 4L << 20;

    /// <summary>Runs it until it is ready, stopped or failed; never throws.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            Stage(DownloadStages.Resolving);
            CheckSpace(live.Record);
            for (int index = 0; index < live.Record.Files.Count; index++)
            {
                await FileAsync(index, cancellationToken).ConfigureAwait(false);
            }

            if (live.Record.ExtraBytes > 0)
            {
                CheckSpace(live.Record);
            }

            DownloadOutcome outcome = await finisher.FinishAsync(live.Record, Stage, cancellationToken).ConfigureAwait(false);
            End(DownloadStages.Ready, outcome.Words, outcome.Result, resumable: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            End(DownloadStages.Stopped, $"Stopped at {Sizes.Words(live.Body().BytesDone)}. Resume to continue from there.", null, resumable: true);
        }
        catch (DownloadFailure failed)
        {
            End(DownloadStages.Failed, failed.Message, null, failed.Resumable);
        }
        catch (Ag1Exception failed)
        {
            End(DownloadStages.Failed, failed.Message, null, resumable: failed.Code == ErrorCodes.LocalSaveFailed);
        }
        catch (InvalidDataException)
        {
            End(DownloadStages.Failed, "The downloaded archive could not be read. Try a different release.", null, resumable: false);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            End(DownloadStages.Failed, "A file could not be written: " + failed.Message + " Resume to try again.", null, resumable: true);
        }
        catch (Exception unexpected) when (unexpected is not OutOfMemoryException)
        {
            End(DownloadStages.Failed, $"The download could not finish ({unexpected.GetType().Name}). Start it again.", null, resumable: false);
        }
    }

    private async Task FileAsync(int index, CancellationToken cancellationToken)
    {
        DownloadFile file = live.Record.Files[index];
        live.BeginFile(index, live.Record.Files.Take(index).Sum(static done => done.Bytes ?? 0));
        if (file.Done && !File.Exists(file.Destination))
        {
            // A previously fetched part of a multi-file model may have been removed while stopped.
            file = file with { Done = false, ETag = null, CreatedByDownload = false };
            Remember(index, file);
        }

        if (File.Exists(file.Destination))
        {
            // Moved into place before a restart could note it: a whole file of the published size is checked again and kept.
            if (file.Done && !file.Unchanged(file.Destination))
            {
                file = file with { CreatedByDownload = false, Done = false };
                Remember(index, file);
            }

            if ((!file.Done && file.Sha256 is null) || file.Bytes is not { } size || new FileInfo(file.Destination).Length != size || File.Exists(file.PartPath()))
            {
                throw new DownloadFailure($"A file named {Path.GetFileName(file.Destination)} is already in {Path.GetDirectoryName(file.Destination)}; it was left as it is. Move it away, or use it as it is.", resumable: true);
            }

            await VerifyAsync(index, file, file.Destination, ours: false, cancellationToken).ConfigureAwait(false);
            Remember(index, file with { Done = true });
            return;
        }

        Stage(DownloadStages.Downloading);
        Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
        long next = CheckInterval;
        void Progress(long have, long? total)
        {
            live.Fetched(have, total);
            if (have >= next)
            {
                CheckSpace(live.Record, index, have);
                next = have + CheckInterval;
            }
        }

        file = await fetcher.FetchAsync(file, live.Record.Hosts, Progress, known => Remembered(index, known), cancellationToken).ConfigureAwait(false);
        await VerifyAsync(index, file, file.PartPath(), ours: true, cancellationToken).ConfigureAwait(false);
        File.Move(file.PartPath(), file.Destination, overwrite: false);
        Remember(index, (file with { Done = true }).RememberClosed());
    }

    /// <summary>
    /// Checks the file against its published checksum. A part that does not match is deleted, so it is never taken for whole; a file
    /// that was at the destination already (<paramref name="ours"/> false) is never deleted, only refused.
    /// </summary>
    private async Task VerifyAsync(int index, DownloadFile file, string path, bool ours, CancellationToken cancellationToken)
    {
        if (file.Sha256 is not { } sha256)
        {
            return;
        }

        Stage(DownloadStages.Verifying);
        if (!await DownloadFetcher.VerifyAsync(path, sha256, live.Checked, cancellationToken).ConfigureAwait(false))
        {
            if (!ours)
            {
                if (file.Done)
                {
                    Remember(index, file with { CreatedByDownload = false, Done = false });
                }

                throw new DownloadFailure($"A file named {Path.GetFileName(path)} is already in {Path.GetDirectoryName(path)} and is not the one its source publishes; it was left as it is. Move it away, then resume.", resumable: true);
            }

            File.Delete(path);
            Remember(index, file with { ETag = null, CreatedByDownload = false });
            throw new DownloadFailure($"{file.Name} did not match the checksum its source publishes, so it was deleted. Resume to fetch it again; if it happens again, the source may have changed it.", resumable: true);
        }
    }

    /// <summary>Fails before anything is fetched when the disk cannot hold what is left to fetch, the finishing and a margin.</summary>
    private void CheckSpace(DownloadRecord record, int current = -1, long written = 0)
    {
        decimal required = record.ExtraBytes + (decimal)Margin;
        for (int index = 0; index < record.Files.Count; index++)
        {
            DownloadFile file = record.Files[index];
            if (File.Exists(file.Destination))
            {
                continue;
            }

            long have = index == current ? written
                : file.CreatedByDownload != false && File.Exists(file.PartPath()) ? new FileInfo(file.PartPath()).Length : 0;
            required += file.Bytes is { } size ? Math.Max(0, size - have) : index == current ? CheckInterval : 0;
        }

        if (required > long.MaxValue)
        {
            throw new DownloadFailure("The download size reported by the server is too large.", resumable: false);
        }

        long needed = (long)required;
        string folder = Path.GetDirectoryName(record.Files[0].Destination)!;
        long free = freeSpace(folder);
        if (free < needed)
        {
            string drive = Path.GetPathRoot(folder) ?? folder;
            throw new DownloadFailure($"There is not enough free space on {drive}: this needs about {Sizes.Words(needed)} and {Sizes.Words(free)} is free. Free some space, then resume.", resumable: true);
        }
    }

    private Task Remembered(int index, DownloadFile file)
    {
        Remember(index, file);
        // The server may have been the first to tell us how large this file is.
        CheckSpace(live.Record, index, new FileInfo(file.PartPath()).Length);
        return Task.CompletedTask;
    }

    private void Remember(int index, DownloadFile file) =>
        save(live.Change(record => record with { Files = [.. record.Files.Select((one, at) => at == index ? file : one)] }));

    private void Stage(string stage)
    {
        save(live.Change(record => record with { Stage = stage, Reason = null }));
        publish();
    }

    private void End(string stage, string? reason, string? result, bool resumable)
    {
        save(live.Change(record => record with
        {
            Stage = stage,
            Reason = reason,
            Result = result,
            Resumable = resumable,
            Files = [.. record.Files.Select(static file => file is { CreatedByDownload: true, Done: false, SavedBytes: null }
                ? file.RememberClosed() : file)],
        }));
        publish();
    }
}
