using System.Globalization;
using Ag1.Domain.Containment;

namespace Ag1.Testing.Containment;

/// <summary>
/// A fixed set of container stems that the tests of every process and every worktree of this machine share (2026-12-03). Windows
/// keeps one entry per distinct AppContainer that ever ran, for the whole sign-in, and its table filled in a night of test runs
/// that made a new container for every test workspace; with the pool, a test run starts only containers that ran before.
/// <para>
/// A slot is held by an open handle to its lock file, <c>slot-NN.lock</c> in the pool's folder, opened with no sharing and deleted
/// when closed. Holding it is having the handle: when the holder ends, normally or killed, Windows closes the handle and deletes
/// the file, so a crashed test never keeps a slot. A test that finds every slot held waits for one, woken when a lock file goes
/// (and every <see cref="Recheck"/> in case the notice was missed), and fails after <see cref="MaxWait"/> naming the holders; it
/// never makes a name of its own.
/// </para>
/// </summary>
public sealed class ContainerPool
{
    /// <summary>
    /// The size of <see cref="Shared"/>: xUnit runs up to one test class per logical processor at once in a test process (24 on
    /// the owner's PC), most container tests hold one slot and a few two, and a full run starts several container suites at
    /// once; past 64, tests wait rather than add containers. 64 slots are at most 256 containers, about a ninth of the table
    /// that filled on 2026-12-03.
    /// </summary>
    public const int SharedSize = 64;

    /// <summary>The size of <see cref="Fresh"/>: the few tests that create and delete profiles by name, one at a time each.</summary>
    public const int FreshSize = 4;

    private const string LockPrefix = "slot-";
    private const string LockSuffix = ".lock";

    private readonly TimeProvider _time;

    /// <summary>Creates a pool of <paramref name="size"/> slots in <paramref name="directory"/>, its stems marked by <paramref name="tag"/>.</summary>
    public ContainerPool(string directory, ushort tag, int size, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        Directory = System.IO.Directory.CreateDirectory(directory).FullName;
        Tag = tag;
        Size = size;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The pool every test that grants a workspace leases from: in <c>%TEMP%\ag1s-test-containers\shared</c>.</summary>
    public static ContainerPool Shared { get; } = new(Path.Combine(Path.GetTempPath(), "ag1s-test-containers", "shared"), 0x5001, SharedSize);

    /// <summary>
    /// The second, tiny pool: names for the tests that create and delete AppContainer profiles themselves rather than through a
    /// grant (the profile tests), so that they never share a name with a grant of the shared pool.
    /// </summary>
    public static ContainerPool Fresh { get; } = new(Path.Combine(Path.GetTempPath(), "ag1s-test-containers", "fresh"), 0xF001, FreshSize);

    /// <summary>The folder of the lock files.</summary>
    public string Directory { get; }

    /// <summary>What marks this pool's stems.</summary>
    public ushort Tag { get; }

    /// <summary>How many slots there are.</summary>
    public int Size { get; }

    /// <summary>How long a lease waits for a slot before it fails.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How often a waiting lease looks again even without a notice.</summary>
    public TimeSpan Recheck { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The stem of slot <paramref name="slot"/>: <c>ag1s.ct.7e57&lt;tag&gt;&lt;slot&gt;</c>.</summary>
    public string StemOf(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, Size);
        return CapabilityNames.ContainerPrefix + string.Create(CultureInfo.InvariantCulture, $"7e57{Tag:x4}{slot:x24}");
    }

    /// <summary>Every stem of the pool, in slot order.</summary>
    public IReadOnlyList<string> Stems => [.. Enumerable.Range(0, Size).Select(StemOf)];

    /// <summary>Whether <paramref name="stem"/> is one of this pool's.</summary>
    public bool Owns(string stem) => Stems.Contains(stem, StringComparer.Ordinal);

    /// <summary>A free slot held for the caller, or null when every slot is held.</summary>
    public ContainerLease? TryLease() => Enumerable.Range(0, Size).Select(TryHold).FirstOrDefault(static held => held is not null);

    /// <summary>A slot held for the caller; while every slot is held, waits for one, and fails after <see cref="MaxWait"/>.</summary>
    /// <exception cref="TimeoutException">No slot came free in time; the message names who held them.</exception>
    public async Task<ContainerLease> LeaseAsync(CancellationToken cancellationToken) =>
        TryLease() ?? await WaitForSlotAsync(cancellationToken).ConfigureAwait(false);

    private async Task<ContainerLease> WaitForSlotAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = _time.GetUtcNow() + MaxWait;
        using var watcher = new FileSystemWatcher(Directory, LockPrefix + "*" + LockSuffix);
        var freed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Deleted += (_, _) => freed.TrySetResult();
        watcher.EnableRaisingEvents = true;
        TaskCompletionSource current = freed;
        while (true)
        {
            if (TryLease() is { } lease)
            {
                return lease;
            }

            TimeSpan left = deadline - _time.GetUtcNow();
            if (left <= TimeSpan.Zero)
            {
                throw new TimeoutException(string.Create(CultureInfo.InvariantCulture, $"Every one of the {Size} test container slots in {Directory} stayed held for {MaxWait}; a test never makes a container name of its own. Held by: {string.Join("; ", Holders())}"));
            }

            try
            {
                await current.Task.WaitAsync(left < Recheck ? left : Recheck, _time, cancellationToken).ConfigureAwait(false);
                freed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            catch (TimeoutException)
            {
                // Looked at again: a notice can be missed, and the deadline is checked each time round.
            }

            current = freed;
        }
    }

    /// <summary>Who holds each held slot, as their lock files say.</summary>
    public IReadOnlyList<string> Holders()
    {
        var holders = new List<string>();
        for (int slot = 0; slot < Size; slot++)
        {
            try
            {
                using var file = new FileStream(LockPath(slot), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                holders.Add(string.Create(CultureInfo.InvariantCulture, $"slot {slot}: {reader.ReadToEnd().Trim()}"));
            }
            catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
            {
                // Free, or going: either way not a holder to name.
            }
        }

        return holders;
    }

    private string LockPath(int slot) => Path.Combine(Directory, string.Create(CultureInfo.InvariantCulture, $"{LockPrefix}{slot:d2}{LockSuffix}"));

    private ContainerLease? TryHold(int slot)
    {
        try
        {
            var held = new FileStream(LockPath(slot), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, bufferSize: 1, FileOptions.DeleteOnClose);
            try
            {
                using var self = System.Diagnostics.Process.GetCurrentProcess();
                byte[] who = System.Text.Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"process {Environment.ProcessId} ({self.ProcessName}) in {Environment.CurrentDirectory}"));
                held.SetLength(0);
                held.Write(who);
                held.Flush();
                return new ContainerLease(slot, StemOf(slot), held);
            }
            catch
            {
                held.Dispose();
                throw;
            }
        }
        catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
        {
            // Held by another (a sharing violation), or deleted and not yet gone.
            return null;
        }
    }
}
