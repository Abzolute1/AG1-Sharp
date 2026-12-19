using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.Tests.LocalModels.Support;
using static Ag1.Host.Tests.LocalModels.DownloadBench;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>Download recovery protects existing files through interruption, replacement, failed writes, and retry.</summary>
public sealed class DownloadRecoveryTests : IDisposable
{
    private readonly DownloadBench _bench = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _bench.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_discard_can_be_retried_after_the_busy_file_is_released(bool listLocked)
    {
        _bench.Server.Serve(Url, _bench.Bytes).CutAt = 1_048_576;
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        string path = _bench.Destination + ".part";
        string locked = listLocked ? Path.Combine(_bench.Root, "local", "downloads.json") : path;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Ag1Exception blocked = await Assert.ThrowsAsync<Ag1Exception>(() => engine.DiscardAsync(started.Id));
            Assert.Equal(ErrorCodes.LocalSaveFailed, blocked.Code);
            Assert.True(File.Exists(path));
            Assert.Equal(started.Id, Assert.Single(engine.List()).Id);
        }

        await using DownloadEngine reopened = _bench.Engine();
        Assert.Equal(started.Id, Assert.Single(reopened.List()).Id);
        Assert.Empty(await reopened.DiscardAsync(started.Id));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_different_part_left_while_stopped_is_neither_resumed_nor_discarded(bool resume)
    {
        _bench.Server.Serve(Url, _bench.Bytes).CutAt = 1_048_576;
        await using DownloadEngine first = _bench.Engine();
        DownloadBody started = first.Start(_bench.Record(Sha(_bench.Bytes)));
        await first.WhenSettledAsync(started.Id);
        string path = _bench.Destination + ".part";
        byte[] replacement = Content(1_048_576, seed: 11);
        await File.WriteAllBytesAsync(path, replacement, Ct);
        File.SetLastWriteTimeUtc(path, new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc));

        await using DownloadEngine after = _bench.Engine();
        if (resume)
        {
            after.Resume(started.Id);
            await after.WhenSettledAsync(started.Id);
            Assert.Equal(DownloadStages.Failed, after.Get(started.Id).Stage);
            Assert.Single(_bench.Server.Requests);
        }

        await after.DiscardAsync(started.Id);
        Assert.True(File.Exists(path));
        Assert.Equal(replacement, await File.ReadAllBytesAsync(path, Ct));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task A_different_staged_file_left_while_stopped_is_never_discarded(bool resume, bool sameLength)
    {
        const string second = "https://github.com/ggml-org/llama.cpp/releases/download/b1/other.zip";
        _bench.Server.Serve(Url, _bench.Bytes);
        _bench.Server.Serve(second, _bench.Bytes).CutAt = 1_048_576;
        await using DownloadEngine first = _bench.Engine();
        string path = Path.Combine(first.Staging, "build", "file.zip");
        DownloadRecord record = _bench.Record(Sha(_bench.Bytes));
        DownloadFile file = record.Files[0] with { Destination = path };
        DownloadFile other = file with { Url = second, Destination = path + ".other", Name = "other.zip" };
        DownloadBody started = first.Start(record with { Files = [file, other] });
        await first.WhenSettledAsync(started.Id);
        Assert.True(File.Exists(path));
        byte[] replacement = Content(sameLength ? _bench.Bytes.Length : 1_024, seed: 11);
        await File.WriteAllBytesAsync(path, replacement, Ct);
        File.SetLastWriteTimeUtc(path, new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc));

        await using DownloadEngine after = _bench.Engine();
        if (resume)
        {
            after.Resume(started.Id);
            await after.WhenSettledAsync(started.Id);
            Assert.Equal(DownloadStages.Failed, after.Get(started.Id).Stage);
        }

        await after.DiscardAsync(started.Id);
        Assert.True(File.Exists(path));
        Assert.Equal(replacement, await File.ReadAllBytesAsync(path, Ct));
        Assert.False(File.Exists(other.PartPath()));
    }

    [Fact]
    public async Task Discarding_an_unstarted_transfer_leaves_existing_directories_alone()
    {
        await using DownloadEngine engine = _bench.Engine(freeSpace: 0);
        string folder = Path.Combine(engine.Staging, "build");
        Directory.CreateDirectory(folder);
        DownloadRecord record = _bench.Record(Sha(_bench.Bytes));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Destination = Path.Combine(folder, "file.zip") }] });
        await engine.WhenSettledAsync(started.Id);
        await engine.DiscardAsync(started.Id);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public async Task A_transfer_cannot_start_without_a_durable_record_for_its_files()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        string folder = Directory.CreateDirectory(Path.Combine(_bench.Root, "local")).FullName;
        string path = Path.Combine(folder, "downloads.json");
        await File.WriteAllTextAsync(path, """{"version":1}""", Ct);
        await using DownloadEngine engine = _bench.Engine();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Empty(engine.List());
            Ag1Exception failure = Assert.Throws<Ag1Exception>(() => engine.Start(_bench.Record(Sha(_bench.Bytes))));
            Assert.Equal(ErrorCodes.LocalSaveFailed, failure.Code);
            Assert.Empty(_bench.Server.Requests);
            Assert.Empty(engine.List());
        }

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
    }

    [Fact]
    public async Task A_paused_multi_file_download_rechecks_already_installed_files_after_restart()
    {
        const string second = "https://github.com/ggml-org/llama.cpp/releases/download/b1/other.zip";
        _bench.Server.Serve(Url, _bench.Bytes);
        _bench.Server.Serve(second, _bench.Bytes).CutAt = 1_048_576;
        string path = Path.Combine(_bench.Root, "staging", "other.zip");
        DownloadRecord record = _bench.Record(Sha(_bench.Bytes));
        DownloadFile other = record.Files[0] with { Name = "other.zip", Url = second, Destination = path };
        await using DownloadEngine first = _bench.Engine();
        DownloadBody started = first.Start(record with { Files = [record.Files[0], other] });
        await first.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, first.Get(started.Id).Stage);
        Assert.True(File.Exists(_bench.Destination));
        byte[] changed = Content(_bench.Bytes.Length, seed: 6);
        await File.WriteAllBytesAsync(_bench.Destination, changed, Ct);

        await using DownloadEngine after = _bench.Engine();
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, after.Get(started.Id).Stage);
        Assert.Equal(changed, await File.ReadAllBytesAsync(_bench.Destination, Ct));
        File.Delete(_bench.Destination);
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, after.Get(started.Id).Stage);
        Assert.Equal(Sha(_bench.Bytes), Sha(await File.ReadAllBytesAsync(_bench.Destination, Ct)));
        Assert.Equal(Sha(_bench.Bytes), Sha(await File.ReadAllBytesAsync(path, Ct)));
    }

    [Fact]
    public async Task An_unrelated_partial_file_cannot_be_promoted_overwritten_or_discarded()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(_bench.Destination)!);
        byte[] owners = Content(_bench.Bytes.Length, seed: 19);
        await File.WriteAllBytesAsync(_bench.Destination + ".part", owners, Ct);
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.Empty(_bench.Server.Requests);
        await engine.DiscardAsync(started.Id);
        Assert.False(File.Exists(_bench.Destination));
        Assert.Equal(owners, await File.ReadAllBytesAsync(_bench.Destination + ".part", Ct));
    }

    [Fact]
    public async Task Discarding_a_refused_staging_file_cannot_delete_the_preexisting_file()
    {
        await using DownloadEngine engine = _bench.Engine();
        string path = Path.Combine(engine.Staging, "build", "file.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] owners = Content(_bench.Bytes.Length, seed: 3);
        await File.WriteAllBytesAsync(path, owners, Ct);
        DownloadRecord record = _bench.Record(Sha(_bench.Bytes));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Destination = path }] });
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        await engine.DiscardAsync(started.Id);

        Assert.True(File.Exists(path));
        Assert.Equal(owners, await File.ReadAllBytesAsync(path, Ct));
        Assert.Empty(_bench.Server.Requests);
    }

    [Fact]
    public async Task Discarding_history_leaves_files_created_after_the_transfer_alone()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        await File.WriteAllTextAsync(_bench.Destination + ".part", "another download", Ct);

        await engine.DiscardAsync(started.Id);
        Assert.True(File.Exists(_bench.Destination + ".part"));
        Assert.Equal("another download", await File.ReadAllTextAsync(_bench.Destination + ".part", Ct));
    }

    [Fact]
    public async Task An_interruption_after_the_last_byte_needs_a_clean_end_or_a_digest_before_promotion()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes, etag: null);
        asset.CutAt = _bench.Bytes.Length;
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.False(File.Exists(_bench.Destination));

        byte[] changed = Content(_bench.Bytes.Length, seed: 3);
        _bench.Server.Serve(Url, changed, etag: null);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(2, _bench.Server.Requests.Count);
        Assert.Null(_bench.Server.Requests[^1].Range);
        Assert.Equal(changed, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Fact]
    public async Task An_unknown_size_is_checked_again_when_the_response_names_it()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        await using DownloadEngine engine = _bench.Engine(DownloadJob.Margin + (1L << 20));
        DownloadRecord record = _bench.Record(Sha(_bench.Bytes));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Bytes = null }] });
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal(DownloadStages.Failed, failed.Stage);
        Assert.True(failed.Resumable);
        Assert.Contains("not enough free space", failed.Reason, StringComparison.Ordinal);
        Assert.False(File.Exists(_bench.Destination));
        Assert.True(!File.Exists(_bench.Destination + ".part") || new FileInfo(_bench.Destination + ".part").Length == 0);
    }

    [Fact]
    public async Task Space_lost_during_a_transfer_stops_it_and_can_be_recovered_by_resuming()
    {
        byte[] content = Content((12 << 20) + 71);
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, content);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.Hold = waiting;
        asset.HoldAt = 1 << 20;
        long free = DownloadJob.Margin + content.Length;
        await using DownloadEngine engine = _bench.Engine(measured: _ => Interlocked.Read(ref free));
        DownloadRecord record = _bench.Record(Sha(content));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Bytes = content.Length }] });
        await asset.Held.Task.WaitAsync(Ct);
        Interlocked.Exchange(ref free, DownloadJob.Margin - 1);
        waiting.SetResult();
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal(DownloadStages.Failed, failed.Stage);
        Assert.Contains("not enough free space", failed.Reason, StringComparison.Ordinal);
        long kept = new FileInfo(_bench.Destination + ".part").Length;
        Assert.InRange(kept, 1, content.Length - 1);
        Interlocked.Exchange(ref free, DownloadJob.Margin + content.Length - kept);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(FormattableString.Invariant($"bytes={kept}-"), _bench.Server.Requests[^1].Range);
        Assert.Equal(Sha(content), Sha(await File.ReadAllBytesAsync(_bench.Destination, Ct)));
    }
}
