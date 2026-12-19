using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 5 of the local-model brief (2026-12-03): the download engine against a stand-in release server. A download resumes with a
/// range, starts a file again when the server's file changed or it ignores the range, is verified against the published checksum and
/// moved into place only then, checks the free space first, stops and resumes on the owner's word, survives a Host restart as a
/// stopped download, runs once per target, and reports stages and progress as it goes.
/// </summary>
public sealed class DownloadEngineTests : IDisposable
{
    private const string Url = "https://github.com/ggml-org/llama.cpp/releases/download/b1/file.zip";
    private static readonly string[] Hosts = ["github.com", ".githubusercontent.com"];

    private readonly string _root = TestManifest.CreateFolder("ag1s-downloads-");
    private readonly FakeReleaseServer _server = new();
    private readonly List<DownloadBody> _reports = [];
    private readonly Lock _gate = new();
    private readonly byte[] _content = Content(3 * 1024 * 1024 + 123);

    public void Dispose() => TestManifest.DeleteFolder(_root);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_discard_can_be_retried_after_the_busy_file_is_released(bool listLocked)
    {
        _server.Serve(Url, _content).CutAt = 1_048_576;
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        string path = Destination + ".part";
        string locked = listLocked ? Path.Combine(_root, "local", "downloads.json") : path;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Ag1Exception blocked = await Assert.ThrowsAsync<Ag1Exception>(() => engine.DiscardAsync(started.Id));
            Assert.Equal(ErrorCodes.LocalSaveFailed, blocked.Code);
            Assert.True(File.Exists(path));
            Assert.Equal(started.Id, Assert.Single(engine.List()).Id);
        }

        await using DownloadEngine reopened = Engine();
        Assert.Equal(started.Id, Assert.Single(reopened.List()).Id);
        Assert.Empty(await reopened.DiscardAsync(started.Id));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_different_part_left_while_stopped_is_neither_resumed_nor_discarded(bool resume)
    {
        _server.Serve(Url, _content).CutAt = 1_048_576;
        await using DownloadEngine first = Engine();
        DownloadBody started = first.Start(Record(Sha(_content)));
        await first.WhenSettledAsync(started.Id);
        string path = Destination + ".part";
        byte[] replacement = Content(1_048_576, seed: 11);
        await File.WriteAllBytesAsync(path, replacement, Ct);
        File.SetLastWriteTimeUtc(path, new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc));

        await using DownloadEngine after = Engine();
        if (resume)
        {
            after.Resume(started.Id);
            await after.WhenSettledAsync(started.Id);
            Assert.Equal(DownloadStages.Failed, after.Get(started.Id).Stage);
            Assert.Single(_server.Requests);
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
        _server.Serve(Url, _content);
        _server.Serve(second, _content).CutAt = 1_048_576;
        await using DownloadEngine first = Engine();
        string path = Path.Combine(first.Staging, "build", "file.zip");
        DownloadRecord record = Record(Sha(_content));
        DownloadFile file = record.Files[0] with { Destination = path };
        DownloadFile other = file with { Url = second, Destination = path + ".other", Name = "other.zip" };
        DownloadBody started = first.Start(record with { Files = [file, other] });
        await first.WhenSettledAsync(started.Id);
        Assert.True(File.Exists(path));
        byte[] replacement = Content(sameLength ? _content.Length : 1_024, seed: 11);
        await File.WriteAllBytesAsync(path, replacement, Ct);
        File.SetLastWriteTimeUtc(path, new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc));

        await using DownloadEngine after = Engine();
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
        await using DownloadEngine engine = Engine(freeSpace: 0);
        string folder = Path.Combine(engine.Staging, "build");
        Directory.CreateDirectory(folder);
        DownloadRecord record = Record(Sha(_content));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Destination = Path.Combine(folder, "file.zip") }] });
        await engine.WhenSettledAsync(started.Id);
        await engine.DiscardAsync(started.Id);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public async Task A_transfer_cannot_start_without_a_durable_record_for_its_files()
    {
        _server.Serve(Url, _content);
        string folder = Directory.CreateDirectory(Path.Combine(_root, "local")).FullName;
        string path = Path.Combine(folder, "downloads.json");
        await File.WriteAllTextAsync(path, """{"version":1}""", Ct);
        await using DownloadEngine engine = Engine();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Empty(engine.List());
            Ag1Exception failure = Assert.Throws<Ag1Exception>(() => engine.Start(Record(Sha(_content))));
            Assert.Equal(ErrorCodes.LocalSaveFailed, failure.Code);
            Assert.Empty(_server.Requests);
            Assert.Empty(engine.List());
        }

        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
    }

    [Fact]
    public async Task A_paused_multi_file_download_rechecks_already_installed_files_after_restart()
    {
        const string second = "https://github.com/ggml-org/llama.cpp/releases/download/b1/other.zip";
        _server.Serve(Url, _content);
        _server.Serve(second, _content).CutAt = 1_048_576;
        string path = Path.Combine(_root, "staging", "other.zip");
        DownloadRecord record = Record(Sha(_content));
        DownloadFile other = record.Files[0] with { Name = "other.zip", Url = second, Destination = path };
        await using DownloadEngine first = Engine();
        DownloadBody started = first.Start(record with { Files = [record.Files[0], other] });
        await first.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, first.Get(started.Id).Stage);
        Assert.True(File.Exists(Destination));
        byte[] changed = Content(_content.Length, seed: 6);
        await File.WriteAllBytesAsync(Destination, changed, Ct);

        await using DownloadEngine after = Engine();
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, after.Get(started.Id).Stage);
        Assert.Equal(changed, await File.ReadAllBytesAsync(Destination, Ct));
        File.Delete(Destination);
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, after.Get(started.Id).Stage);
        Assert.Equal(Sha(_content), Sha(await File.ReadAllBytesAsync(Destination, Ct)));
        Assert.Equal(Sha(_content), Sha(await File.ReadAllBytesAsync(path, Ct)));
    }

    [Fact]
    public async Task An_unrelated_partial_file_cannot_be_promoted_overwritten_or_discarded()
    {
        _server.Serve(Url, _content);
        Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
        byte[] owners = Content(_content.Length, seed: 19);
        await File.WriteAllBytesAsync(Destination + ".part", owners, Ct);
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.Empty(_server.Requests);
        await engine.DiscardAsync(started.Id);
        Assert.False(File.Exists(Destination));
        Assert.Equal(owners, await File.ReadAllBytesAsync(Destination + ".part", Ct));
    }

    [Fact]
    public async Task Discarding_a_refused_staging_file_cannot_delete_the_preexisting_file()
    {
        await using DownloadEngine engine = Engine();
        string path = Path.Combine(engine.Staging, "build", "file.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] owners = Content(_content.Length, seed: 3);
        await File.WriteAllBytesAsync(path, owners, Ct);
        DownloadRecord record = Record(Sha(_content));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Destination = path }] });
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        await engine.DiscardAsync(started.Id);

        Assert.True(File.Exists(path));
        Assert.Equal(owners, await File.ReadAllBytesAsync(path, Ct));
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task Discarding_history_leaves_files_created_after_the_transfer_alone()
    {
        _server.Serve(Url, _content);
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        await File.WriteAllTextAsync(Destination + ".part", "another download", Ct);

        await engine.DiscardAsync(started.Id);
        Assert.True(File.Exists(Destination + ".part"));
        Assert.Equal("another download", await File.ReadAllTextAsync(Destination + ".part", Ct));
    }

    [Fact]
    public async Task An_interruption_after_the_last_byte_needs_a_clean_end_or_a_digest_before_promotion()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content, etag: null);
        asset.CutAt = _content.Length;
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.False(File.Exists(Destination));

        byte[] changed = Content(_content.Length, seed: 3);
        _server.Serve(Url, changed, etag: null);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(2, _server.Requests.Count);
        Assert.Null(_server.Requests[^1].Range);
        Assert.Equal(changed, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Fact]
    public async Task An_unknown_size_is_checked_again_when_the_response_names_it()
    {
        _server.Serve(Url, _content);
        await using DownloadEngine engine = Engine(DownloadJob.Margin + (1L << 20));
        DownloadRecord record = Record(Sha(_content));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Bytes = null }] });
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal(DownloadStages.Failed, failed.Stage);
        Assert.True(failed.Resumable);
        Assert.Contains("not enough free space", failed.Reason, StringComparison.Ordinal);
        Assert.False(File.Exists(Destination));
        Assert.True(!File.Exists(Destination + ".part") || new FileInfo(Destination + ".part").Length == 0);
    }

    [Fact]
    public async Task Space_lost_during_a_transfer_stops_it_and_can_be_recovered_by_resuming()
    {
        byte[] content = Content((12 << 20) + 71);
        FakeReleaseServer.Asset asset = _server.Serve(Url, content);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.Hold = waiting;
        asset.HoldAt = 1 << 20;
        long free = DownloadJob.Margin + content.Length;
        await using DownloadEngine engine = Engine(measured: _ => Interlocked.Read(ref free));
        DownloadRecord record = Record(Sha(content));
        DownloadBody started = engine.Start(record with { Files = [record.Files[0] with { Bytes = content.Length }] });
        await asset.Held.Task.WaitAsync(Ct);
        Interlocked.Exchange(ref free, DownloadJob.Margin - 1);
        waiting.SetResult();
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal(DownloadStages.Failed, failed.Stage);
        Assert.Contains("not enough free space", failed.Reason, StringComparison.Ordinal);
        long kept = new FileInfo(Destination + ".part").Length;
        Assert.InRange(kept, 1, content.Length - 1);
        Interlocked.Exchange(ref free, DownloadJob.Margin + content.Length - kept);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(FormattableString.Invariant($"bytes={kept}-"), _server.Requests[^1].Range);
        Assert.Equal(Sha(content), Sha(await File.ReadAllBytesAsync(Destination, Ct)));
    }

    [Fact]
    public async Task A_file_is_fetched_through_a_redirect_verified_moved_into_place_and_reported_at_every_stage()
    {
        _server.Redirect(Url, "https://release-assets.githubusercontent.com/signed/file.zip?token=1");
        _server.Serve("https://release-assets.githubusercontent.com/signed/file.zip?token=1", _content);
        await using DownloadEngine engine = Engine();

        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody done = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Ready, "file.zip", "Finished file.zip.", false), (done.Stage, done.Result, done.Reason, done.Resumable));
        Assert.Equal(_content, await File.ReadAllBytesAsync(Destination, Ct));
        Assert.False(File.Exists(Destination + ".part"));
        string[] stages = [.. Reports().Select(static report => report.Stage).Distinct(StringComparer.Ordinal)];
        Assert.Equal([DownloadStages.Resolving, DownloadStages.Downloading, DownloadStages.Verifying, DownloadStages.Ready], stages, StringComparer.Ordinal);
        Assert.Equal(_content.Length, Reports().Last(static report => string.Equals(report.Stage, DownloadStages.Ready, StringComparison.Ordinal)).BytesDone);
        Assert.Equal(2, _server.Requests.Count);
    }

    [Fact]
    public async Task A_redirect_to_a_host_the_source_does_not_publish_from_is_refused_and_nothing_is_kept()
    {
        _server.Redirect(Url, "https://elsewhere.example.com/file.zip");
        _server.Serve("https://elsewhere.example.com/file.zip", _content);
        await using DownloadEngine engine = Engine();

        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, false), (failed.Stage, failed.Resumable));
        Assert.Equal("file.zip leads to elsewhere.example.com, which is not a place its source publishes from, so nothing was fetched from there.", failed.Reason);
        Assert.Single(_server.Requests);
        Assert.False(File.Exists(Destination));
    }

    [Fact]
    public async Task A_cut_connection_fails_resumably_and_the_resume_asks_only_for_the_rest()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.CutAt = 1_048_576;
        await using DownloadEngine engine = Engine();

        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody cut = engine.Get(started.Id);
        long kept = new FileInfo(Destination + ".part").Length;
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal((DownloadStages.Failed, true, 1_048_576L), (cut.Stage, cut.Resumable, kept));
        Assert.Equal("The connection was lost after 1 MB. Resume to continue from there.", cut.Reason);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal("bytes=1048576-", _server.Requests[^1].Range);
        Assert.Equal(_content, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("bytes wrong-range/0")]
    [InlineData("bytes 1048576-1048577/9999999")]
    [InlineData("bytes 0-1048575/1048576")]
    public async Task A_bad_resume_reply_cannot_consume_the_partial_download(string reply)
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.CutAt = 1_048_576;
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);
        byte[] saved = await File.ReadAllBytesAsync(Destination + ".part", Ct);
        Assert.Equal(1_048_576, saved.Length);
        if (reply is "busy")
        {
            _server.Fail(Url, 503);
        }
        else
        {
            asset.RangeOverride = reply;
        }

        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(DownloadStages.Failed, engine.Get(started.Id).Stage);
        Assert.True(engine.Get(started.Id).Resumable);
        Assert.False(File.Exists(Destination));
        Assert.Equal(saved, await File.ReadAllBytesAsync(Destination + ".part", Ct));

        _server.Serve(Url, _content);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal("bytes=1048576-", _server.Requests[^1].Range);
        Assert.Equal(_content, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"v1\"")]
    [InlineData("unquoted")]
    [InlineData("*")]
    public async Task After_restart_an_unverified_part_is_never_joined_to_a_different_file_of_the_same_length(string? tag)
    {
        const int Length = 32 * 1024 * 1024;
        FakeReleaseServer.Asset asset = _server.Serve(Url, Content(Length), tag);
        asset.CutAt = 11 * 1024 * 1024;
        await using DownloadEngine before = Engine();
        DownloadBody started = before.Start(Record(sha256: null) with { Files = [new DownloadFile(Url, "file.zip", Destination, Length, null)] });
        await before.WhenSettledAsync(started.Id);
        Assert.True(before.Get(started.Id).Resumable);

        asset.Content = Content(Length, seed: 7);
        await using DownloadEngine after = Engine();
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Ready, after.Get(started.Id).Stage);
        Assert.Equal([null, null], _server.Requests.Select(static request => request.Range), StringComparer.Ordinal);
        Assert.Equal(Sha(asset.Content), Sha(await File.ReadAllBytesAsync(Destination, Ct)));
    }

    [Fact]
    public async Task A_file_changed_on_the_server_between_attempts_is_fetched_again_from_its_start()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.CutAt = 1_048_576;
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(sha256: null));
        await engine.WhenSettledAsync(started.Id);

        byte[] changed = Content(_content.Length, seed: 7);
        (asset.Content, asset.ETag) = (changed, "\"v2\"");
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal([null, "bytes=1048576-", null], _server.Requests.Select(static request => request.Range), StringComparer.Ordinal);
        Assert.Equal(changed, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Fact]
    public async Task A_server_that_ignores_the_range_gives_the_whole_file_again()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.CutAt = 2_000_000;
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);

        asset.IgnoreRange = true;
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);
        Assert.Equal(2, _server.Requests.Count);

        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(_content, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Fact]
    public async Task A_file_that_does_not_match_its_checksum_is_deleted_and_never_put_in_place()
    {
        _server.Serve(Url, _content);
        await using DownloadEngine engine = Engine();

        DownloadBody started = engine.Start(Record(Sha(Content(10))));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, true), (failed.Stage, failed.Resumable));
        Assert.StartsWith("file.zip did not match the checksum its source publishes, so it was deleted.", failed.Reason, StringComparison.Ordinal);
        Assert.False(File.Exists(Destination));
        Assert.False(File.Exists(Destination + ".part"));
    }

    [Fact]
    public async Task A_file_of_the_same_name_already_at_the_destination_is_never_deleted_even_when_it_is_not_the_published_one()
    {
        _server.Serve(Url, _content);
        Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
        byte[] owners = Content(_content.Length, seed: 9);
        await File.WriteAllBytesAsync(Destination, owners, Ct);
        await using DownloadEngine engine = Engine();

        DownloadBody started = engine.Start(Record(Sha(_content)));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, true), (failed.Stage, failed.Resumable));
        Assert.Equal($"A file named file.zip is already in {Path.GetDirectoryName(Destination)} and is not the one its source publishes; it was left as it is. Move it away, then resume.", failed.Reason);
        Assert.Equal(owners, await File.ReadAllBytesAsync(Destination, Ct));
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task Without_the_free_space_nothing_is_fetched_and_the_owner_is_told_how_much_is_needed()
    {
        _server.Serve(Url, _content);
        await using DownloadEngine engine = Engine(freeSpace: 100L << 20);

        DownloadBody started = engine.Start(Record(Sha(_content), extra: 1L << 30));
        await engine.WhenSettledAsync(started.Id);
        DownloadBody failed = engine.Get(started.Id);

        Assert.Equal((DownloadStages.Failed, true), (failed.Stage, failed.Resumable));
        Assert.Equal($"There is not enough free space on {Path.GetPathRoot(_root)}: this needs about 1.5 GB and 100 MB is free. Free some space, then resume.", failed.Reason);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_stopped_download_keeps_what_it_fetched_and_a_resume_finishes_it()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.HoldAt = 1_048_576;
        await using DownloadEngine engine = Engine();

        DownloadBody started = engine.Start(Record(Sha(_content)));
        await asset.Held.Task.WaitAsync(Ct);
        DownloadBody stopped = await engine.CancelAsync(started.Id);
        Ag1Exception clash = Assert.Throws<Ag1Exception>(() => engine.Start(Record(Sha(_content)) with { Target = "another-source" }));
        Assert.Contains("Resume or discard", clash.Message, StringComparison.Ordinal);
        engine.Resume(started.Id);
        await engine.WhenSettledAsync(started.Id);

        Assert.Equal((DownloadStages.Stopped, true, 1_048_576L), (stopped.Stage, stopped.Resumable, stopped.BytesDone));
        Assert.Equal("Stopped at 1 MB. Resume to continue from there.", stopped.Reason);
        Assert.Equal(DownloadStages.Ready, engine.Get(started.Id).Stage);
        Assert.Equal(_content, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Fact]
    public async Task A_download_moving_when_the_host_stopped_is_stopped_at_the_next_start_and_resumes_from_its_part()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.HoldAt = 2_097_152;
        await using DownloadEngine before = Engine();
        DownloadBody started = before.Start(Record(Sha(_content)));
        await asset.Held.Task.WaitAsync(Ct);

        // A second Host on the same folder, as after a crash: the first never wrote its end.
        await using DownloadEngine after = Engine();
        DownloadBody found = after.Get(started.Id);
        await before.CancelAsync(started.Id);
        after.Resume(started.Id);
        await after.WhenSettledAsync(started.Id);

        Assert.Equal((DownloadStages.Stopped, true), (found.Stage, found.Resumable));
        Assert.Equal("AG1 Sharp closed while this was running. Resume to continue from what was fetched.", found.Reason);
        Assert.Equal("bytes=2097152-", _server.Requests[^1].Range);
        Assert.Equal(_content, await File.ReadAllBytesAsync(Destination, Ct));
    }

    [Fact]
    public async Task Two_downloads_of_the_same_target_do_not_run_at_once_and_a_discard_deletes_what_was_fetched()
    {
        FakeReleaseServer.Asset asset = _server.Serve(Url, _content);
        asset.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        asset.HoldAt = 1_048_576;
        await using DownloadEngine engine = Engine();
        DownloadBody started = engine.Start(Record(Sha(_content)));
        await asset.Held.Task.WaitAsync(Ct);

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => engine.Start(Record(Sha(_content))));
        IReadOnlyList<DownloadBody> left = await engine.DiscardAsync(started.Id);

        Assert.Equal(ErrorCodes.LocalDownloadRefused, refused.Code);
        Assert.Equal("file.zip is already downloading; one download of the same thing runs at a time.", refused.Message);
        Assert.Empty(left);
        Assert.False(File.Exists(Destination + ".part"));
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

    private string Destination => Path.Combine(_root, "staging", "file.zip");

    private static byte[] Content(int length, int seed = 1)
    {
        byte[] bytes = new byte[length];
        for (int index = 0; index < length; index++)
        {
            bytes[index] = (byte)((index * 31) + seed);
        }

        return bytes;
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private DownloadRecord Record(string? sha256, long extra = 0) =>
        new(string.Empty, "test", "file.zip", "file.zip", DownloadStages.Resolving, [new DownloadFile(Url, "file.zip", Destination, _content.Length, sha256)], Hosts, extra, new Dictionary<string, string>(StringComparer.Ordinal), default);

    private DownloadEngine Engine(long freeSpace = long.MaxValue, Func<string, long>? measured = null)
    {
        var engine = new DownloadEngine(Path.Combine(_root, "local"), _server, TimeProvider.System, measured ?? (_ => freeSpace), report =>
        {
            lock (_gate)
            {
                _reports.Add(report);
            }
        });
        engine.Register("test", new NamingFinisher());
        return engine;
    }

    private DownloadBody[] Reports()
    {
        lock (_gate)
        {
            return [.. _reports];
        }
    }

    /// <summary>A finisher that only names what it got.</summary>
    private sealed class NamingFinisher : IDownloadFinisher
    {
        public Task<DownloadOutcome> FinishAsync(DownloadRecord record, Action<string> stage, CancellationToken cancellationToken) =>
            Task.FromResult(new DownloadOutcome(record.Title, $"Finished {record.Title}."));
    }
}
