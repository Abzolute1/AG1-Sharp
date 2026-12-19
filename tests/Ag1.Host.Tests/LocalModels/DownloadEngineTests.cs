using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.Tests.LocalModels.Support;
using static Ag1.Host.Tests.LocalModels.DownloadBench;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 5 of the local-model brief (2026-12-03): the download engine against a stand-in release server. A download resumes with a
/// range, starts a file again when the server's file changed or it ignores the range, is verified against the published checksum and
/// moved into place only then, checks the free space first, stops and resumes on the owner's word, survives a Host restart as a
/// stopped download, runs once per target, and reports stages and progress as it goes.
/// </summary>
public sealed class DownloadEngineTests : IDisposable
{
    private readonly DownloadBench _bench = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task A_file_is_fetched_through_a_redirect_verified_moved_into_place_and_reported_at_every_stage()
    {
        _bench.Server.Redirect(Url, "https://release-assets.githubusercontent.com/signed/file.zip?token=1");
        _bench.Server.Serve("https://release-assets.githubusercontent.com/signed/file.zip?token=1", _bench.Bytes);
        await using DownloadEngine engine = _bench.Engine();

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody done = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Ready, "file.zip", "Finished file.zip.", false), (done.Stage, done.Result, done.Reason, done.Resumable));
        Assert.Equal(_bench.Bytes, await File.ReadAllBytesAsync(_bench.Destination, Ct));
        Assert.False(File.Exists(_bench.Destination + ".part"));
        string[] stages = [.. _bench.Reports().Select(static report => report.Stage).Distinct(StringComparer.Ordinal)];
        Assert.Equal([DownloadStages.Resolving, DownloadStages.Downloading, DownloadStages.Verifying, DownloadStages.Ready], stages, StringComparer.Ordinal);
        Assert.Equal(_bench.Bytes.Length, _bench.Reports().Last(static report => string.Equals(report.Stage, DownloadStages.Ready, StringComparison.Ordinal)).BytesDone);
        Assert.Equal(2, _bench.Server.Requests.Count);
    }

    [Fact]
    public async Task A_redirect_to_a_host_the_source_does_not_publish_from_is_refused_and_nothing_is_kept()
    {
        _bench.Server.Redirect(Url, "https://elsewhere.example.com/file.zip");
        _bench.Server.Serve("https://elsewhere.example.com/file.zip", _bench.Bytes);
        await using DownloadEngine engine = _bench.Engine();

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, false), (failed.Stage, failed.Resumable));
        Assert.Equal("file.zip leads to elsewhere.example.com, which is not a place its source publishes from, so nothing was fetched from there.", failed.Reason);
        Assert.Single(_bench.Server.Requests);
        Assert.False(File.Exists(_bench.Destination));
    }

    [Fact]
    public async Task A_cut_connection_fails_resumably_and_the_resume_asks_only_for_the_rest()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.CutAt = 1_048_576;
        await using DownloadEngine engine = _bench.Engine();

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody cut = engine.Get(started.Id);
        long kept = new FileInfo(_bench.Destination + ".part").Length;
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal((DownloadStages.Failed, true, 1_048_576L), (cut.Stage, cut.Resumable, kept));
        Assert.Equal("The connection was lost after 1 MB. Resume to continue from there.", cut.Reason);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal("bytes=1048576-", _bench.Server.Requests[^1].Range);
        Assert.Equal(_bench.Bytes, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("bytes wrong-range/0")]
    [InlineData("bytes 1048576-1048577/9999999")]
    [InlineData("bytes 0-1048575/1048576")]
    public async Task A_bad_resume_reply_cannot_consume_the_partial_download(string reply)
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.CutAt = 1_048_576;
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);
        byte[] saved = await File.ReadAllBytesAsync(_bench.Destination + ".part", Ct);
        Assert.Equal(1_048_576, saved.Length);
        if (reply is "busy")
        {
            _bench.Server.Fail(Url, 503);
        }
        else
        {
            asset.RangeOverride = reply;
        }

        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.True(engine.Get(started.Id).Resumable);
        Assert.False(File.Exists(_bench.Destination));
        Assert.Equal(saved, await File.ReadAllBytesAsync(_bench.Destination + ".part", Ct));

        _bench.Server.Serve(Url, _bench.Bytes);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal("bytes=1048576-", _bench.Server.Requests[^1].Range);
        Assert.Equal(_bench.Bytes, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"v1\"")]
    [InlineData("unquoted")]
    [InlineData("*")]
    public async Task After_restart_an_unverified_part_is_never_joined_to_a_different_file_of_the_same_length(string? tag)
    {
        const int Length = 32 * 1024 * 1024;
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, Content(Length), tag);
        asset.CutAt = 11 * 1024 * 1024;
        await using DownloadEngine before = _bench.Engine();
        DownloadBody started = before.Start(_bench.Record(sha256: null) with { Files = [new DownloadFile(Url, "file.zip", _bench.Destination, Length, null)] });
        await before.WhenSettledAsync(started.Id);
        Assert.True(before.Get(started.Id).Resumable);

        asset.Content = Content(Length, seed: 7);
        await using DownloadEngine after = _bench.Engine();
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Ready, after.Get(started.Id).Stage);
        Assert.Equal([null, null], _bench.Server.Requests.Select(static request => request.Range), StringComparer.Ordinal);
        Assert.Equal(Sha(asset.Content), Sha(await File.ReadAllBytesAsync(_bench.Destination, Ct)));
    }

    [Fact]
    public async Task A_file_changed_on_the_server_between_attempts_is_fetched_again_from_its_start()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.CutAt = 1_048_576;
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);

        byte[] changed = Content(_bench.Bytes.Length, seed: 7);
        (asset.Content, asset.ETag) = (changed, "\"v2\"");
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal([null, "bytes=1048576-", null], _bench.Server.Requests.Select(static request => request.Range), StringComparer.Ordinal);
        Assert.Equal(changed, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Fact]
    public async Task A_server_that_ignores_the_range_gives_the_whole_file_again()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.CutAt = 2_000_000;
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);

        asset.IgnoreRange = true;
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(2, _bench.Server.Requests.Count);

        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(_bench.Bytes, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Fact]
    public async Task A_file_that_does_not_match_its_checksum_is_deleted_and_never_put_in_place()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        await using DownloadEngine engine = _bench.Engine();

        DownloadBody started = engine.Start(_bench.Record(Sha(Content(10))));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, true), (failed.Stage, failed.Resumable));
        Assert.StartsWith("file.zip did not match the checksum its source publishes, so it was deleted.", failed.Reason, StringComparison.Ordinal);
        Assert.False(File.Exists(_bench.Destination));
        Assert.False(File.Exists(_bench.Destination + ".part"));
    }

    [Fact]
    public async Task A_file_of_the_same_name_already_at_the_destination_is_never_deleted_even_when_it_is_not_the_published_one()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(_bench.Destination)!);
        byte[] owners = Content(_bench.Bytes.Length, seed: 9);
        await File.WriteAllBytesAsync(_bench.Destination, owners, Ct);
        await using DownloadEngine engine = _bench.Engine();

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, true), (failed.Stage, failed.Resumable));
        Assert.Equal($"A file named file.zip is already in {Path.GetDirectoryName(_bench.Destination)} and is not the one its source publishes; it was left as it is. Move it away, then resume.", failed.Reason);
        Assert.Equal(owners, await File.ReadAllBytesAsync(_bench.Destination, Ct));
        Assert.Empty(_bench.Server.Requests);
    }

    [Fact]
    public async Task Without_the_free_space_nothing_is_fetched_and_the_owner_is_told_how_much_is_needed()
    {
        _bench.Server.Serve(Url, _bench.Bytes);
        await using DownloadEngine engine = _bench.Engine(freeSpace: 100L << 20);

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes), extra: 1L << 30));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, true), (failed.Stage, failed.Resumable));
        Assert.Equal($"There is not enough free space on {Path.GetPathRoot(_bench.Root)}: this needs about 1.5 GB and 100 MB is free. Free some space, then resume.", failed.Reason);
        Assert.Empty(_bench.Server.Requests);
    }

    [Fact]
    public async Task A_stopped_download_keeps_what_it_fetched_and_a_resume_finishes_it()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.HoldAt = 1_048_576;
        await using DownloadEngine engine = _bench.Engine();

        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await asset.Held.Task.WaitAsync(Ct);
        DownloadBody stopped = await engine.CancelAsync(started.Id);
        Ag1Exception clash = Assert.Throws<Ag1Exception>(() => engine.Start(_bench.Record(Sha(_bench.Bytes)) with { Target = "another-source" }));
        Assert.Contains("Resume or discard", clash.Message, StringComparison.Ordinal);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal((DownloadStages.Stopped, true, 1_048_576L), (stopped.Stage, stopped.Resumable, stopped.BytesDone));
        Assert.Equal("Stopped at 1 MB. Resume to continue from there.", stopped.Reason);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(_bench.Bytes, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Fact]
    public async Task A_download_moving_when_the_host_stopped_is_stopped_at_the_next_start_and_resumes_from_its_part()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.HoldAt = 2_097_152;
        await using DownloadEngine before = _bench.Engine();
        DownloadBody started = before.Start(_bench.Record(Sha(_bench.Bytes)));
        await asset.Held.Task.WaitAsync(Ct);

        // A second Host on the same folder, as after a crash: the first never wrote its end.
        await using DownloadEngine after = _bench.Engine();
        DownloadBody found = after.Get(started.Id);
        await before.CancelAsync(started.Id);
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);

        Assert.Equal((DownloadStages.Stopped, true), (found.Stage, found.Resumable));
        Assert.Equal("AG1 Sharp closed while this was running. Resume to continue from what was fetched.", found.Reason);
        Assert.Equal("bytes=2097152-", _bench.Server.Requests[^1].Range);
        Assert.Equal(_bench.Bytes, await File.ReadAllBytesAsync(_bench.Destination, Ct));
    }

    [Fact]
    public async Task Two_downloads_of_the_same_target_do_not_run_at_once_and_a_discard_deletes_what_was_fetched()
    {
        FakeReleaseServer.Asset asset = _bench.Server.Serve(Url, _bench.Bytes);
        asset.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.HoldAt = 1_048_576;
        await using DownloadEngine engine = _bench.Engine();
        DownloadBody started = engine.Start(_bench.Record(Sha(_bench.Bytes)));
        await asset.Held.Task.WaitAsync(Ct);

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => engine.Start(_bench.Record(Sha(_bench.Bytes))));
        IReadOnlyList<DownloadBody> left = await engine.DiscardAsync(started.Id);

        Assert.Equal(ErrorCodes.LocalDownloadRefused, refused.Code);
        Assert.Equal("file.zip is already downloading; one download of the same thing runs at a time.", refused.Message);
        Assert.Empty(left);
        Assert.False(File.Exists(_bench.Destination + ".part"));
    }

    [Fact]
    public void The_speed_is_smoothed_over_the_last_seconds_and_gives_the_time_left()
    {
        var meter = new DownloadMeter();
        for (int second = 0; second <= 4; second++)
        {
            meter.Sample(TimeSpan.FromSeconds(second), second * 10_000_000L);
        }

        Assert.Equal(10_000_000, meter.BytesPerSecond, precision: 3);
        Assert.Equal(5, meter.SecondsLeft(50_000_000));
        Assert.Null(meter.SecondsLeft(null));

        for (int second = 5; second <= 9; second++)
        {
            meter.Sample(TimeSpan.FromSeconds(second), 40_000_000L);
        }

        Assert.Equal(0, meter.BytesPerSecond);
        Assert.Null(meter.SecondsLeft(50_000_000));
    }
}
