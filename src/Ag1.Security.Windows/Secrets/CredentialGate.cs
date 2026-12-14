namespace Ag1.Security.Windows.Secrets;

/// <summary>
/// What makes each Credential Manager call alone (2026-12-10): a named mutex shared by every AG1 Sharp process of the Windows session,
/// or, when that mutex cannot be made or opened, a lock inside this process. It never stops the vault: a wait that runs out makes the
/// call without the gate, as every build did before it, and a gate that could not be made is never an exception.
/// </summary>
internal sealed class CredentialGate : IDisposable
{
    private readonly Mutex? _shared;
    private readonly Lock _local = new();
    private readonly TimeSpan _wait;

    /// <summary>The gate named <paramref name="name"/>, waited for at most <paramref name="wait"/> per call.</summary>
    public CredentialGate(string name, TimeSpan wait)
    {
        _wait = wait;
        try
        {
            _shared = new Mutex(initiallyOwned: false, name);
        }
        catch (Exception refused) when (refused is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            // The name is another kind of object's, or a mutex this process may not open: the threads of this process still go one at a time.
            _shared = null;
        }
    }

    /// <summary>What a call holds while it runs.</summary>
    internal enum Taken
    {
        /// <summary>Nothing: the wait ran out, and the call is made as before the gate.</summary>
        None,

        /// <summary>The lock inside this process, as the named mutex could not be had.</summary>
        Local,

        /// <summary>The named mutex.</summary>
        Shared,
    }

    /// <summary>Whether the gate is the named mutex shared with other processes.</summary>
    public bool IsShared => _shared is not null;

    /// <summary>Waits for the gate, at most the gate's wait; disposing the answer releases what was taken and nothing else.</summary>
    public Held Enter()
    {
        if (_shared is null)
        {
            return new Held(this, _local.TryEnter(_wait) ? Taken.Local : Taken.None);
        }

        try
        {
            return new Held(this, _shared.WaitOne(_wait) ? Taken.Shared : Taken.None);
        }
        catch (AbandonedMutexException)
        {
            // A process ended while it held the gate; this thread holds it now, and the store is as Windows left it.
            return new Held(this, Taken.Shared);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _shared?.Dispose();

    /// <summary>The gate as one call holds it; released on the thread that entered.</summary>
    internal readonly struct Held : IDisposable
    {
        private readonly CredentialGate _gate;

        internal Held(CredentialGate gate, Taken taken)
        {
            _gate = gate;
            What = taken;
        }

        /// <summary>What this call holds.</summary>
        public Taken What { get; }

        /// <inheritdoc />
        public void Dispose()
        {
            switch (What)
            {
                case Taken.Shared:
                    _gate._shared!.ReleaseMutex();
                    break;
                case Taken.Local:
                    _gate._local.Exit();
                    break;
            }
        }
    }
}
