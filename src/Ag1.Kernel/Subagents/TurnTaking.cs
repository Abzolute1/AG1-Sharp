namespace Ag1.Kernel.Subagents;

/// <summary>
/// The one baton the children of a parallel step pass round (parallel subagents of 2026-12-03). The Kernel code of the step runs
/// one child at a time, the holder's; a child lets go while awaiting a model or tool, or to let a sibling settle a shared spend
/// allowance. Waits overlap and the work between them never does. The baton goes round the children in the order they were
/// admitted, and a child whose wait has not ended when the baton reaches it keeps it until it has. What each child does, and in
/// what order every event of the step is written, therefore depend on the answers alone and never on how long they took: the same
/// answers write the same journal, which is what makes a parallel run replayable.
/// </summary>
internal sealed class TurnTaking
{
    private readonly Lock _gate = new();
    private readonly List<Seat> _ring = [];
    private Seat? _holder;

    /// <summary>The seat of the child whose code runs on this flow, while it takes part in a step; null outside one.</summary>
    private static readonly AsyncLocal<Seat?> Taken = new();

    /// <summary>The seat this flow holds, or null when it takes part in no parallel step.</summary>
    public static Seat? Current => Taken.Value;

    /// <summary>How many children take part now.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _ring.Count;
            }
        }
    }

    /// <summary>
    /// A new seat, after every seat there is. The first seat of an empty ring holds the baton at once. Called by the step before it
    /// starts, or by the holder, so the order of the ring is the order of the calls that admitted them.
    /// </summary>
    public Seat Join()
    {
        lock (_gate)
        {
            var seat = new Seat(this);
            _ring.Add(seat);
            if (_holder is null)
            {
                _holder = seat;
                seat.Signal();
            }

            return seat;
        }
    }

    /// <summary>Runs <paramref name="work"/> on <paramref name="seat"/>, from when it first holds the baton until it gives up its seat.</summary>
    public static async Task RunAsync(Seat seat, Func<Task> work)
    {
        Taken.Value = seat;
        try
        {
            await seat.AcquireAsync().ConfigureAwait(false);
            await work().ConfigureAwait(false);
        }
        finally
        {
            seat.Leave();
            Taken.Value = null;
        }
    }

    /// <summary>The baton passes from <paramref name="seat"/> to the next seat of the ring; with no other seat it stays.</summary>
    private void Pass(Seat seat)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_holder, seat))
            {
                throw new InvalidOperationException("Only the child that holds the baton passes it.");
            }

            int at = _ring.IndexOf(seat);
            _holder = _ring[(at + 1) % _ring.Count];
            _holder.Signal();
        }
    }

    /// <summary><paramref name="seat"/> leaves the ring; when it held the baton, the next seat takes it.</summary>
    private void Leave(Seat seat)
    {
        lock (_gate)
        {
            int at = _ring.IndexOf(seat);
            if (at < 0)
            {
                return;
            }

            _ring.RemoveAt(at);
            if (!ReferenceEquals(_holder, seat))
            {
                return;
            }

            _holder = _ring.Count == 0 ? null : _ring[at % _ring.Count];
            _holder?.Signal();
        }
    }

    private bool Holds(Seat seat)
    {
        lock (_gate)
        {
            return ReferenceEquals(_holder, seat);
        }
    }

    /// <summary>One child's place in the ring.</summary>
    internal sealed class Seat
    {
        private readonly TurnTaking _ring;
        private TaskCompletionSource _turn = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Seat(TurnTaking ring) => _ring = ring;

        /// <summary>
        /// Lets the baton go while <paramref name="started"/>, already begun, is awaited, and takes it back in the ring's order. The
        /// wait is never cut short: a child that is stopped is stopped through its own token, which ends what it waits on.
        /// </summary>
        public async Task<T> AwaitAsync<T>(Task<T> started)
        {
            _ring.Pass(this);
            try
            {
                return await started.ConfigureAwait(false);
            }
            finally
            {
                await AcquireAsync().ConfigureAwait(false);
            }
        }

        /// <summary>Waits until this seat holds the baton.</summary>
        public Task AcquireAsync()
        {
            lock (_ring._gate)
            {
                if (ReferenceEquals(_ring._holder, this))
                {
                    return Task.CompletedTask;
                }

                if (_turn.Task.IsCompleted)
                {
                    _turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                return _turn.Task;
            }
        }

        /// <summary>Only the current holder sets or clears its claim.</summary>
        internal bool SpendClaimed { get; set; }

        /// <summary>
        /// A sibling must take its turn to record a charge and release its claim. Yield in the
        /// usual order, then recheck the balance. With no claim in this ring, the charge must
        /// be from a different session, so wait for it without spinning the ring.
        /// </summary>
        internal Task WaitForSpendAsync(Task changed, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_ring._gate)
            {
                if (!_ring._ring.Exists(static child => child.SpendClaimed))
                {
                    return changed.WaitAsync(cancellationToken);
                }
            }

            _ring.Pass(this);
            return AcquireAsync();
        }

        /// <summary>Whether this seat holds the baton now.</summary>
        public bool Holding => _ring.Holds(this);

        /// <summary>Joins a new seat to the ring this seat is in, after every seat there is.</summary>
        public Seat Admit() => _ring.Join();

        internal void Signal()
        {
            // Called under the ring's lock.
            _turn.TrySetResult();
        }

        internal void Leave() => _ring.Leave(this);
    }
}
