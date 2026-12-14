using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// "Keep the model server running when AG1 closes" (the owner's request of 2026-12-13), on real processes: stand-in servers listening on
/// ports of their own (<see cref="StandInServers"/>). Off, closing ends the whole tree, as before; on, the tree runs on and the next run
/// finds it, starts no second one and can stop it; a server AG1 did not start is never stopped; the switch holds at once for a running
/// server; a launcher's server is followed after the launcher exits; and a desktop that dies without closing (its job's handle closed by
/// Windows, here by the finalizer, with none of AG1's closing steps) ends the tree when off and leaves it when on.
/// </summary>
public sealed class LocalServerOwnerTests : IDisposable
{
    private readonly string _desktop = Directory.CreateTempSubdirectory("ag1s-keep-server-").FullName;
    private readonly StandInServers _servers = new();

    /// <summary>The owner of a desktop about to die, held only until it does.</summary>
    private static readonly List<LocalServerOwner> Dying = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Record => Path.Combine(_desktop, LocalServerOwner.RecordName);

    [Fact]
    public async Task Off_closing_ends_the_server_AG1_started_and_forgets_it()
    {
        (Process listener, int port) = await _servers.ListenerAsync(Ct);
        var owner = new LocalServerOwner(_desktop, keep: false);
        Assert.True(owner.Take(listener.Handle));
        Assert.True(owner.IsRunning);
        Assert.True(File.Exists(Record));

        owner.Dispose();

        Assert.True(StandInServers.Ends(listener));
        Assert.False(await StandInServers.AnswersAsync(port, Ct));
        Assert.False(File.Exists(Record));
    }

    [Fact]
    public async Task On_closing_leaves_it_running_and_the_next_run_finds_it_starts_no_second_and_can_stop_it()
    {
        (Process listener, int port) = await _servers.ListenerAsync(Ct);
        using (var first = new LocalServerOwner(_desktop, keep: true))
        {
            Assert.True(first.Take(listener.Handle));
        }

        Assert.False(listener.HasExited);
        Assert.True(await StandInServers.AnswersAsync(port, Ct));

        // The next run: the record names it, so it is AG1's; it answers, so nothing is started.
        using var next = new LocalServerOwner(_desktop, keep: true);
        Assert.True(next.Adopt());
        int starts = 0;
        var starter = new LocalModelStarter((_, _, _) => { starts++; return null; }, static () => null);
        Assert.Null(await starter.EnsureAsync(_desktop, token => StandInServers.AnswersAsync(port, token), Clock(), Ct));
        Assert.Equal(0, starts);
        Assert.True(next.IsRunning);

        // "Stop the server": it ends, and is forgotten.
        Assert.True(next.Stop());
        Assert.True(StandInServers.Ends(listener));
        Assert.False(next.IsRunning);
        Assert.False(File.Exists(Record));
        Assert.False(next.Stop());
    }

    [Fact]
    public async Task A_kept_server_found_by_a_later_run_with_the_switch_off_ends_when_that_run_closes()
    {
        (Process listener, _) = await _servers.ListenerAsync(Ct);
        using (var first = new LocalServerOwner(_desktop, keep: true))
        {
            Assert.True(first.Take(listener.Handle));
        }

        var next = new LocalServerOwner(_desktop, keep: false);
        Assert.True(next.Adopt());
        next.Dispose();

        Assert.True(StandInServers.Ends(listener));
        Assert.False(File.Exists(Record));
    }

    [Fact]
    public async Task Flipping_the_switch_while_the_server_runs_changes_what_closing_does()
    {
        // Off, then on: it runs on.
        (Process kept, _) = await _servers.ListenerAsync(Ct);
        using (var owner = new LocalServerOwner(_desktop, keep: false))
        {
            Assert.True(owner.Take(kept.Handle));
            owner.Keep = true;
        }

        Assert.False(kept.HasExited);

        // A later run finds it kept, and turning the switch off there ends it when that run closes.
        using (var later = new LocalServerOwner(_desktop, keep: true))
        {
            Assert.True(later.Adopt());
            later.Keep = false;
        }

        Assert.True(StandInServers.Ends(kept));

        // On, then off: it ends.
        (Process ended, _) = await _servers.ListenerAsync(Ct);
        using (var owner = new LocalServerOwner(_desktop, keep: true))
        {
            Assert.True(owner.Take(ended.Handle));
            owner.Keep = false;
        }

        Assert.True(StandInServers.Ends(ended));
    }

    [Fact]
    public async Task A_server_started_outside_AG1_is_never_stopped_in_either_position_even_when_a_record_names_its_id()
    {
        (Process outside, int port) = await _servers.ListenerAsync(Ct);

        foreach (bool keep in new[] { false, true })
        {
            // A record from a process that had this id before: the id matches, the time it was created does not.
            await File.WriteAllTextAsync(Record, $"{outside.Id}\t{outside.StartTime.ToFileTimeUtc() - 1}\t{outside.MainModule!.FileName}\n", Ct);
            var owner = new LocalServerOwner(_desktop, keep);
            Assert.False(owner.Adopt());
            var starter = new LocalModelStarter(static (_, _, _) => "nothing is started here", static () => null);
            Assert.Null(await starter.EnsureAsync(_desktop, token => StandInServers.AnswersAsync(port, token), Clock(), Ct));
            Assert.True(starter.Found);
            Assert.False(owner.IsRunning);
            Assert.False(owner.Stop());
            owner.Keep = !keep;
            owner.Dispose();
        }

        Assert.False(outside.HasExited);
        Assert.True(await StandInServers.AnswersAsync(port, Ct));
    }

    [Fact]
    public async Task A_launchers_server_is_followed_after_the_launcher_exits_kept_found_and_stopped()
    {
        Process launcher = _servers.Launcher();
        using (var owner = new LocalServerOwner(_desktop, keep: true))
        {
            Assert.True(owner.Take(launcher.Handle));
            (Process server, int port) = await _servers.GoAsync(launcher, Ct);
            Assert.True(StandInServers.Ends(launcher));
            owner.Note();

            // Only the launcher's server runs; the record names it, not the launcher.
            Assert.True(owner.IsRunning);
            Assert.Contains(server.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t", await File.ReadAllTextAsync(Record, Ct), StringComparison.Ordinal);
            Assert.True(await StandInServers.AnswersAsync(port, Ct));
        }

        using var next = new LocalServerOwner(_desktop, keep: true);
        Assert.True(next.Adopt());
        Assert.True(next.Stop());
        Assert.False(next.IsRunning);
    }

    [Fact]
    public async Task Off_a_launchers_server_ends_with_the_desktop_after_the_launcher_exited()
    {
        Process launcher = _servers.Launcher();
        var owner = new LocalServerOwner(_desktop, keep: false);
        Assert.True(owner.Take(launcher.Handle));
        (Process server, _) = await _servers.GoAsync(launcher, Ct);
        Assert.True(StandInServers.Ends(launcher));

        owner.Dispose();

        Assert.True(StandInServers.Ends(server));
    }

    [Fact]
    public async Task A_desktop_that_dies_ends_the_server_when_off_and_leaves_it_for_the_next_run_when_on()
    {
        (Process ended, _) = await _servers.ListenerAsync(Ct);
        Die(_desktop, keep: false, ended.Handle);
        Collect();
        Assert.True(StandInServers.Ends(ended));

        (Process kept, _) = await _servers.ListenerAsync(Ct);
        Die(_desktop, keep: true, kept.Handle);
        Collect();
        Assert.False(kept.HasExited);
        using var next = new LocalServerOwner(_desktop, keep: false);
        Assert.True(next.Adopt());
        Assert.True(next.Stop());
        Assert.True(StandInServers.Ends(kept));
    }

    public void Dispose()
    {
        _servers.Dispose();
        Directory.Delete(_desktop, recursive: true);
    }

    /// <summary>A desktop that takes the server and dies: its owner is dropped without closing, as a crash leaves it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Die(string desktop, bool keep, nint process)
    {
        var owner = new LocalServerOwner(desktop, keep);
        Dying.Add(owner);
        Assert.True(owner.Take(process));
    }

    /// <summary>Windows closes a dead process's handles; here the finalizers close the dropped owner's, with none of its own steps.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect()
    {
        Dying.Clear();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static FakeTimeProvider Clock()
    {
        FakeTimeProvider time = TestClock.Create();
        time.AutoAdvanceAmount = TimeSpan.FromSeconds(2);
        return time;
    }
}
