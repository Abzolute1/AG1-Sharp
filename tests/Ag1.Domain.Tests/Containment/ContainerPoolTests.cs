using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Testing.Containment;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Domain.Tests.Containment;

/// <summary>
/// The tests' fixed pool of container names (2026-12-03): slots are leased and given back, a holder that dies gives its slot back
/// with its process, and a test that finds every slot held waits for one and never makes a name of its own. Each test has a pool
/// of its own in a folder of its own, so these run beside every other test without touching the shared pool.
/// </summary>
public sealed class ContainerPoolTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ag1s-pool-test-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_slot_is_held_by_one_lease_at_a_time_and_comes_back_when_the_lease_ends()
    {
        var pool = new ContainerPool(_folder, 0x7001, 3);

        using (ContainerLease first = Lease(pool))
        using (ContainerLease second = Lease(pool))
        {
            Assert.Equal(0, first.Slot);
            Assert.Equal(1, second.Slot);
            Assert.NotEqual(first.Stem, second.Stem, StringComparer.Ordinal);
            Assert.Equal(pool.StemOf(0), first.Stem, StringComparer.Ordinal);
        }

        using ContainerLease again = Lease(pool);
        Assert.Equal(0, again.Slot);
    }

    [Fact]
    public void Every_stem_of_a_pool_is_a_container_stem_of_its_own_and_the_two_shared_pools_never_meet()
    {
        var pool = new ContainerPool(_folder, 0x7002, 5);

        Assert.All(pool.Stems, static stem => Assert.True(CapabilityNames.IsContainerStem(stem), stem));
        Assert.Equal(5, pool.Stems.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("ag1s.ct.7e577002000000000000000000000004", pool.StemOf(4));
        Assert.True(pool.Owns(pool.StemOf(2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.StemOf(5));

        Assert.Equal(ContainerPool.SharedSize, ContainerPool.Shared.Stems.Count);
        Assert.Equal(ContainerPool.FreshSize, ContainerPool.Fresh.Stems.Count);
        Assert.Empty(ContainerPool.Shared.Stems.Intersect(ContainerPool.Fresh.Stems, StringComparer.Ordinal));
        Assert.NotEqual(ContainerPool.Shared.Directory, ContainerPool.Fresh.Directory, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_lease_on_a_full_pool_waits_for_a_slot_and_gets_one_of_the_pool_never_a_new_name()
    {
        var pool = new ContainerPool(_folder, 0x7003, 1);
        ContainerLease held = Lease(pool);
        string only = held.Stem;

        Task<ContainerLease> waiting = pool.LeaseAsync(Ct);
        Assert.False(waiting.IsCompleted);
        Assert.Null(pool.TryLease());

        held.Dispose();
        using ContainerLease taken = await waiting;
        Assert.Equal(only, taken.Stem, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_lease_that_waited_too_long_fails_and_names_who_holds_the_slots()
    {
        var clock = new FakeTimeProvider();
        var pool = new ContainerPool(_folder, 0x7004, 1, clock) { MaxWait = TimeSpan.FromMinutes(1), Recheck = TimeSpan.FromMinutes(1) };
        using ContainerLease held = Lease(pool);

        Task<ContainerLease> waiting = pool.LeaseAsync(Ct);
        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));

        TimeoutException failed = await Assert.ThrowsAsync<TimeoutException>(() => waiting);
        Assert.Contains("never makes a container name of its own", failed.Message, StringComparison.Ordinal);
        Assert.Contains($"process {Environment.ProcessId}", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_holder_that_is_killed_gives_its_slot_back_with_its_process()
    {
        var pool = new ContainerPool(_folder, 0x7005, 1) { Recheck = TimeSpan.FromMilliseconds(100) };
        string lockFile = Path.Combine(_folder, "slot-00.lock");

        // Another process holds the slot's file open, as a test process that leased it does, and is then killed.
        using var opened = new FileSystemWatcher(_folder, "slot-00.lock");
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        opened.Created += (_, _) => holding.TrySetResult();
        opened.Changed += (_, _) => holding.TrySetResult();
        opened.EnableRaisingEvents = true;
        using Process holder = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c \"ping -n 120 127.0.0.1 > \"{lockFile}\"\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            await holding.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.Null(pool.TryLease());
            Task<ContainerLease> waiting = pool.LeaseAsync(Ct);
            Assert.False(waiting.IsCompleted);

            holder.Kill(entireProcessTree: true);
            await holder.WaitForExitAsync(Ct);

            using ContainerLease taken = await waiting;
            Assert.Equal(0, taken.Slot);
        }
        finally
        {
            if (!holder.HasExited)
            {
                holder.Kill(entireProcessTree: true);
            }
        }
    }

    [Fact]
    public async Task A_tests_names_take_one_slot_per_workspace_keep_it_after_the_revoke_and_give_every_slot_back_at_the_end()
    {
        var pool = new ContainerPool(_folder, 0x7006, 2);
        var told = new List<string>();
        var first = new WorkspaceId(0xA1);
        var second = new WorkspaceId(0xA2);
        string one;
        using (var names = new PooledContainers(pool, told.Add))
        {
            one = await names.StemOfAsync(first, 1, 1, Ct);
            Assert.Equal(one, await names.StemOfAsync(first, 9, 9, Ct), StringComparer.Ordinal);
            string two = await names.StemOfAsync(second, 1, 1, Ct);
            Assert.NotEqual(one, two, StringComparer.Ordinal);
            Assert.Equal([one, two], told, StringComparer.Ordinal);
            Assert.Null(pool.TryLease());
            Assert.True(pool.Owns(one) && pool.Owns(two));
        }

        using ContainerLease back = Lease(pool);
        Assert.Equal(one, back.Stem, StringComparer.Ordinal);
        var disposed = new PooledContainers(pool);
        disposed.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await disposed.StemOfAsync(first, 1, 1, Ct));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static ContainerLease Lease(ContainerPool pool) => pool.TryLease() ?? throw new InvalidOperationException("The pool had no free slot.");
}
