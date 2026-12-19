using Ag1.Domain.Ids;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>Profile handles can outlive the last process in a job. Revoke must finish, or leave its ownership record for retry.</summary>
public sealed class ScratchReleaseTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ag1s-scratch-release-");
    private readonly WorkspaceId _id = new(71);
    private readonly WatchedClock _clock = new(new());

    private string Session => Path.Combine(_root.FullName, "sessions", "s1");

    private string Marker => Path.Combine(Session, "workspace");

    private FileStream Start()
    {
        Directory.CreateDirectory(Session);
        File.WriteAllText(Marker, _id.ToString());
        string other = Path.Combine(_root.FullName, "sessions", "s2");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "workspace"), new WorkspaceId(72).ToString());
        string profile = Path.Combine(Session, "z-profile", "AC", "Microsoft");
        Directory.CreateDirectory(profile);
        return new FileStream(Path.Combine(profile, "open"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    private Task<int> RemoveAsync(CancellationToken token) =>
        SessionScratch.DeleteForWorkspaceAsync(_root.FullName, _id, _clock, token).AsTask();

    [Fact]
    public async Task Cleanup_resumes_after_a_profile_handle_closes_and_leaves_other_sessions_alone()
    {
        await using FileStream held = Start();
        Task<int> removal = RemoveAsync(TestContext.Current.CancellationToken);
        TimeSpan? due = await _clock.NextOrNoneAsync(removal);
        Assert.NotNull(due);
        Assert.Equal(_id.ToString(), await File.ReadAllTextAsync(Marker, TestContext.Current.CancellationToken));
        await held.DisposeAsync();
        _clock.Clock.Advance(due.Value);

        Assert.Equal(1, await removal);
        Assert.False(Directory.Exists(Session));
        Assert.Equal(new WorkspaceId(72).ToString(), await File.ReadAllTextAsync(Path.Combine(_root.FullName, "sessions", "s2", "workspace"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_permanent_lock_surfaces_the_error_and_keeps_the_session_discoverable_for_a_later_revoke()
    {
        await using FileStream held = Start();
        Task<int> removal = RemoveAsync(TestContext.Current.CancellationToken);
        int attempts = 0;
        while (await _clock.NextOrNoneAsync(removal) is { } due)
        {
            Assert.InRange(++attempts, 1, 8);
            _clock.Clock.Advance(due);
        }

        await Assert.ThrowsAsync<IOException>(() => removal);
        Assert.True(attempts > 0);
        Assert.Equal(_id.ToString(), await File.ReadAllTextAsync(Marker, TestContext.Current.CancellationToken));
        await held.DisposeAsync();
        Assert.Equal(1, await RemoveAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cancellation_while_waiting_does_not_consume_the_ownership_record()
    {
        await using FileStream held = Start();
        using var stop = new CancellationTokenSource();
        Task<int> removal = RemoveAsync(stop.Token);
        Assert.NotNull(await _clock.NextOrNoneAsync(removal));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => removal);
        Assert.Equal(_id.ToString(), await File.ReadAllTextAsync(Marker, TestContext.Current.CancellationToken));
        await held.DisposeAsync();
        Assert.Equal(1, await RemoveAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_locked_directory_is_retried_with_the_owner_record_intact_even_if_it_is_the_session_itself(bool session)
    {
        await Start().DisposeAsync();
        string path = session ? Session : Path.Combine(Session, "z-profile", "AC", "Microsoft");
        AbsolutePath.Outcome opened = AbsolutePath.Open(
            path,
            FILE_ACCESS_RIGHTS.FILE_LIST_DIRECTORY | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
            directory: true,
            out var folder);
        using (folder)
        {
            Assert.Equal(AbsolutePath.Outcome.Opened, opened);
            Task<int> removal = RemoveAsync(TestContext.Current.CancellationToken);
            TimeSpan? due = await _clock.NextOrNoneAsync(removal);
            Assert.NotNull(due);
            Assert.Equal(_id.ToString(), await File.ReadAllTextAsync(Marker, TestContext.Current.CancellationToken));
            folder.Dispose();
            _clock.Clock.Advance(due.Value);
            Assert.Equal(1, await removal);
        }

        Assert.False(Directory.Exists(Session));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
