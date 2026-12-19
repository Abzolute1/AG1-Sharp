using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;

namespace Ag1.Host.LocalModels.Downloads;

/// <summary>
/// The downloads of llama.cpp builds and models (owner's decisions of 2026-12-03), shared by both: resumable, verified, one at a time
/// per target, cancelled and resumed by the owner, and reported four times a second while bytes move (<see cref="Tick"/>) and at every
/// change of stage. They are kept in <c>local\downloads.json</c>: a Host that stops while one runs finds it stopped at the next start,
/// with what was fetched kept for a resume, and never a partial file at its destination.
/// </summary>
internal sealed class DownloadEngine : IAsyncDisposable
{
    /// <summary>How often a moving download is reported.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The folder under the Host's <c>local</c> folder for files fetched before they are unpacked.</summary>
    public const string StagingName = "downloads";

    private readonly Lock _gate = new();
    private readonly JsonFile<DownloadsFile> _file;
    private readonly DownloadFetcher _fetcher;
    private readonly TimeProvider _time;
    private readonly Func<string, long> _freeSpace;
    private readonly Action<DownloadBody> _publish;
    private readonly Dictionary<string, IDownloadFinisher> _finishers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DownloadLive Live, CancellationTokenSource Stop, Task Run)> _running = new(StringComparer.Ordinal);

    /// <summary>The downloads of the Host's <c>local</c> folder <paramref name="localDirectory"/>.</summary>
    /// <param name="localDirectory">The Host's <c>local</c> folder.</param>
    /// <param name="egress">The Host's egress.</param>
    /// <param name="time">The clock of the reports and of the idle limit.</param>
    /// <param name="freeSpace">The free bytes of the disk that holds a folder.</param>
    /// <param name="publish">Sends a report to every client that listens.</param>
    public DownloadEngine(string localDirectory, IEgressClient egress, TimeProvider time, Func<string, long> freeSpace, Action<DownloadBody> publish)
    {
        Staging = Path.Combine(localDirectory, StagingName);
        _file = new JsonFile<DownloadsFile>(Path.Combine(localDirectory, "downloads.json"), LocalJsonContext.Default.DownloadsFile, static () => new DownloadsFile(1), static read => read.Version == 1);
        _fetcher = new DownloadFetcher(egress, time);
        _time = time;
        _freeSpace = freeSpace;
        _publish = publish;

        // A download that was moving when the Host stopped is stopped now, with what it fetched kept.
        DownloadsFile state = _file.Value;
        if (state.Downloads?.Any(static record => IsMoving(record.Stage)) == true)
        {
            Save(state with { Downloads = [.. state.Downloads.Select(static record => IsMoving(record.Stage) ? record with { Stage = DownloadStages.Stopped, Reason = "AG1 Sharp closed while this was running. Resume to continue from what was fetched.", Resumable = true } : record)] });
        }
    }

    /// <summary>The folder for files fetched before they are unpacked: one folder per download.</summary>
    public string Staging { get; }

    /// <summary>Names the finisher of downloads of <paramref name="kind"/>.</summary>
    public void Register(string kind, IDownloadFinisher finisher) => _finishers[kind] = finisher;

    /// <summary>Every download, newest first.</summary>
    public IReadOnlyList<DownloadBody> List()
    {
        lock (_gate)
        {
            return [.. (_file.Value.Downloads ?? []).Reverse().Select(Body)];
        }
    }

    /// <summary>The download <paramref name="id"/> now.</summary>
    public DownloadBody Get(string id)
    {
        lock (_gate)
        {
            return Body(Find(id));
        }
    }

    /// <summary>Starts a download like <paramref name="template"/>, whose id is given here; refused while one of the same target runs.</summary>
    public DownloadBody Start(DownloadRecord template)
    {
        ArgumentNullException.ThrowIfNull(template);
        lock (_gate)
        {
            if (_running.Values.Select(static job => job.Live.Record).FirstOrDefault(running => string.Equals(running.Target, template.Target, StringComparison.OrdinalIgnoreCase)) is { } running)
            {
                throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"{running.Title} is already downloading; one download of the same thing runs at a time.");
            }

            DownloadsFile state = _file.Value;
            RequireExclusive(template, state.Downloads ?? []);
            DownloadRecord record = template with { Id = "d" + state.Next.ToString(CultureInfo.InvariantCulture), Stage = DownloadStages.Resolving, CreatedUtc = _time.GetUtcNow() };
            Save(state with { Downloads = [.. state.Downloads ?? [], record], Next = state.Next + 1 });
            return Launch(record);
        }
    }

    /// <summary>Stops the download <paramref name="id"/>, keeping what it fetched.</summary>
    public async Task<DownloadBody> CancelAsync(string id)
    {
        (DownloadLive Live, CancellationTokenSource Stop, Task Run) job;
        lock (_gate)
        {
            if (!_running.TryGetValue(id, out job))
            {
                return Body(Find(id));
            }
        }

        try
        {
            await job.Stop.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // It ended between the look and the cancel.
        }

        await job.Run.ConfigureAwait(false);
        return Get(id);
    }

    /// <summary>Resumes the stopped or failed download <paramref name="id"/> from what it kept.</summary>
    public DownloadBody Resume(string id)
    {
        lock (_gate)
        {
            DownloadRecord record = Find(id);
            if (_running.ContainsKey(id) || record.Stage is not (DownloadStages.Stopped or DownloadStages.Failed) || !record.Resumable)
            {
                throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, record.Stage is DownloadStages.Ready ? $"{record.Title} is done already." : _running.ContainsKey(id) ? $"{record.Title} is running." : $"{record.Title} cannot be resumed: {record.Reason} Start it again instead.");
            }

            if (_running.Values.Any(job => string.Equals(job.Live.Record.Target, record.Target, StringComparison.OrdinalIgnoreCase)))
            {
                throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"Another download of {record.Title} is running; one runs at a time.");
            }

            RequireExclusive(record, _file.Value.Downloads ?? []);
            return Launch(record);
        }
    }

    private static IEnumerable<string> Paths(DownloadRecord record) =>
        record.Files.SelectMany(static file => new[] { Path.GetFullPath(file.Destination), Path.GetFullPath(file.PartPath()) });

    private static void RequireExclusive(DownloadRecord record, IReadOnlyList<DownloadRecord> others)
    {
        var paths = Paths(record).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (paths.Count != record.Files.Count * 2)
        {
            throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, "Two files in this download have the same destination. Choose a different source.");
        }

        foreach (DownloadRecord other in others)
        {
            if (other.Stage is not DownloadStages.Ready && !string.Equals(other.Id, record.Id, StringComparison.Ordinal) && Paths(other).Any(paths.Contains))
            {
                throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"{other.Title} already uses this location. Resume or discard that download first.");
            }
        }
    }

    /// <summary>Forgets the download <paramref name="id"/>, stopping it first, and deletes what it fetched that is not in use: its parts and its staging folder.</summary>
    public async Task<IReadOnlyList<DownloadBody>> DiscardAsync(string id)
    {
        await CancelAsync(id).ConfigureAwait(false);
        DownloadRecord record;
        lock (_gate)
        {
            record = Find(id);
            DownloadsFile state = _file.Value;
            if (_running.ContainsKey(id))
            {
                throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, "The download resumed. Stop it before discarding it.");
            }

            DownloadRecord[] remaining = [.. (state.Downloads ?? []).Where(one => !string.Equals(one.Id, id, StringComparison.Ordinal))];
            var shared = remaining.SelectMany(Paths).ToHashSet(StringComparer.OrdinalIgnoreCase);
            DeleteUnshared(record, shared);
            Save(state with { Downloads = remaining });
        }

        return List();
    }

    private void DeleteUnshared(DownloadRecord record, HashSet<string> shared)
    {
        // Its parts; and what it fetched into the staging folder, which nothing else uses. A model fetched into its folder stays.
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Staging)) + Path.DirectorySeparatorChar;
        foreach (DownloadFile file in record.Files)
        {
            if (!shared.Contains(Path.GetFullPath(file.PartPath())))
            {
                File.Delete(file.PartPath());
            }

            if (!shared.Contains(Path.GetFullPath(file.Destination)) && Path.GetFullPath(file.Destination).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(file.Destination);
            }
        }

        foreach (string folder in record.Files.Select(static file => Path.GetDirectoryName(Path.GetFullPath(file.Destination))!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if ((folder + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
    }

    /// <summary>Stops every running download, keeping what each fetched, as the Host stops.</summary>
    public async ValueTask DisposeAsync()
    {
        string[] running;
        lock (_gate)
        {
            running = [.. _running.Keys];
        }

        foreach (string id in running)
        {
            await CancelAsync(id).ConfigureAwait(false);
        }
    }

    /// <summary>Completes when the download <paramref name="id"/> is not running.</summary>
    public Task WhenSettledAsync(string id)
    {
        lock (_gate)
        {
            return _running.TryGetValue(id, out var job) ? job.Run : Task.CompletedTask;
        }
    }

    private static bool IsMoving(string stage) => stage is DownloadStages.Resolving or DownloadStages.Downloading or DownloadStages.Verifying or DownloadStages.Unpacking;

    /// <summary>Starts running <paramref name="record"/> on a worker, with its ticker. Called under the lock.</summary>
    private DownloadBody Launch(DownloadRecord record)
    {
        IDownloadFinisher finisher = _finishers.TryGetValue(record.Kind, out IDownloadFinisher? found) ? found : throw new InvalidOperationException($"No finisher for downloads of {record.Kind}.");
        var live = new DownloadLive(record with { Stage = DownloadStages.Resolving, Reason = null }, _time);
        var stop = new CancellationTokenSource();
        var job = new DownloadJob(_fetcher, finisher, _freeSpace, live, Remember, () => _publish(live.Body()));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task run = Task.Run(async () =>
        {
            await started.Task.ConfigureAwait(false);
            Task ticker = TickAsync(live, stop.Token);
            await job.RunAsync(stop.Token).ConfigureAwait(false);
            lock (_gate)
            {
                _running.Remove(record.Id);
            }

            await stop.CancelAsync().ConfigureAwait(false);
            await ticker.ConfigureAwait(false);
            stop.Dispose();
        });
        _running[record.Id] = (live, stop, run);
        started.SetResult();
        return live.Body();
    }

    /// <summary>Reports a moving download every <see cref="Tick"/> until it ends.</summary>
    private async Task TickAsync(DownloadLive live, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Tick, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
            {
                if (live.Moving)
                {
                    _publish(live.Body());
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The download ended.
        }
    }

    private void Remember(DownloadRecord record)
    {
        lock (_gate)
        {
            DownloadsFile state = _file.Value;
            Save(state with { Downloads = [.. (state.Downloads ?? []).Select(one => string.Equals(one.Id, record.Id, StringComparison.Ordinal) ? record : one)] });
        }
    }

    private DownloadBody Body(DownloadRecord record) =>
        _running.TryGetValue(record.Id, out var job) ? job.Live.Body() : DownloadBodies.Resting(record);

    private DownloadRecord Find(string id) =>
        _file.Value.Downloads?.FirstOrDefault(record => string.Equals(record.Id, id, StringComparison.Ordinal))
        ?? throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"There is no download '{id}'. 'ag1s local download list' lists them.");

    private void Save(DownloadsFile state)
    {
        try
        {
            _file.Write(state);
        }
        catch (IOException)
        {
            // Kept in memory and written with the next change; a download goes on without its record.
        }
    }
}
