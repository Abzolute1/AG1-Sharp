using System.Security.Cryptography;
using Ag1.Security.Windows.Secrets;

namespace Ag1.Security.Windows.Tests.Secrets;

/// <summary>
/// The gate of the Credential Manager's calls never stops the vault (2026-12-10): a name it cannot have as a mutex leaves a lock inside
/// the process, never an exception; a holder that does not let go makes a call wait at most the gate's wait and then go ahead without
/// it, releasing nothing it did not take; a holder that ended without letting go leaves the gate to the next call.
/// </summary>
public sealed class CredentialGateTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_name_taken_by_another_kind_of_object_leaves_a_lock_inside_the_process()
    {
        string name = Name();
        using var other = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        using var gate = new CredentialGate(name, TimeSpan.Zero);

        // The lock is held by the thread that took it; another thread finds it taken and, with no wait, goes ahead without it.
        CredentialGate.Taken first, meanwhile = CredentialGate.Taken.Shared;
        bool answered;
        using (CredentialGate.Held held = gate.Enter())
        {
            first = held.What;
            var another = new Thread(() => meanwhile = TakeAndRelease(gate)) { IsBackground = true };
            another.Start();
            answered = another.Join(Bound);
        }

        CredentialGate.Taken after = await Task.Run(() => TakeAndRelease(gate), Ct).WaitAsync(Bound, Ct);

        Assert.Equal((false, true, CredentialGate.Taken.Local, CredentialGate.Taken.None, CredentialGate.Taken.Local), (gate.IsShared, answered, first, meanwhile, after));
    }

    [Fact]
    public async Task A_holder_that_does_not_let_go_delays_a_call_by_the_wait_and_no_more()
    {
        string name = Name();
        using var gate = new CredentialGate(name, TimeSpan.Zero);
        using var held = new ManualResetEventSlim();
        using var letGo = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var mutex = new Mutex(false, name);
            mutex.WaitOne();
            held.Set();
            letGo.Wait();
            mutex.ReleaseMutex();
        })
        { IsBackground = true };
        holder.Start();
        held.Wait(Ct);

        // Released by the same thread that entered; a release of what was not taken would throw.
        CredentialGate.Taken waiting = await Task.Run(() => TakeAndRelease(gate), Ct).WaitAsync(Bound, Ct);
        letGo.Set();
        holder.Join();
        CredentialGate.Taken freed = await Task.Run(() => TakeAndRelease(gate), Ct).WaitAsync(Bound, Ct);

        Assert.Equal((true, CredentialGate.Taken.None, CredentialGate.Taken.Shared), (gate.IsShared, waiting, freed));
    }

    [Fact]
    public async Task A_holder_that_ended_without_letting_go_leaves_the_gate_to_the_next_call()
    {
        string name = Name();
        using var gate = new CredentialGate(name, Bound);
        var holder = new Thread(() =>
        {
            // The handle is closed, the mutex never released: it is abandoned as the thread ends.
            using var mutex = new Mutex(false, name);
            mutex.WaitOne();
        })
        { IsBackground = true };
        holder.Start();
        holder.Join();

        CredentialGate.Taken taken = await Task.Run(() => TakeAndRelease(gate), Ct).WaitAsync(Bound, Ct);

        Assert.Equal(CredentialGate.Taken.Shared, taken);
    }

    private static CredentialGate.Taken TakeAndRelease(CredentialGate gate)
    {
        using CredentialGate.Held held = gate.Enter();
        return held.What;
    }

    private static string Name() => @"Local\AG1Sharp.Test.Gate." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
}
