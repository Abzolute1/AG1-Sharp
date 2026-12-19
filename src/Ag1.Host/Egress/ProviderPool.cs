using System.Net;
using System.Runtime.ExceptionServices;

namespace Ag1.Host.Egress;

/// <summary>
/// The provider egress's connections, kept between requests (audit 2026-12-02, P10): one handler per origin, pinned to the checked
/// address its first connection reached, so that a session's next request reuses the connection and its TLS session instead of a
/// new handshake. A handler is handed out for <see cref="Lifetime"/> at most, and only while the address it is pinned to is among the
/// addresses the request's own resolution checked; after that a new one is made from the new resolution, and the old one is disposed
/// once the last answer that runs on it is done. A new handler's first connection tries each checked address in turn, a new attempt
/// every <see cref="Stagger"/> while the earlier ones have not come about, and the first that does wins (P5). No proxy is used, and
/// the handler adds nothing to a request: what the egress checked is what it sends.
/// </summary>
internal sealed class ProviderPool : IDisposable
{
    /// <summary>How long one handler is handed out, and how long any of its connections is used.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>How long a connection attempt has before the next address is tried as well (RFC 8305's connection attempt delay).</summary>
    public static readonly TimeSpan Stagger = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Pinned> _live = new(StringComparer.Ordinal);
    private readonly List<Pinned> _retired = [];
    private bool _disposed;

    /// <summary>A pool whose lifetimes and staggers run on <paramref name="time"/>.</summary>
    public ProviderPool(TimeProvider time) => _time = time;

    /// <summary>
    /// A lease on the handler of <paramref name="origin"/>: the live one when it may serve <paramref name="addresses"/>, else a new one
    /// that connects through <paramref name="connect"/>. The lease is released when the answer is done with.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The pool is disposed.</exception>
    public Lease Rent(string origin, IReadOnlyList<IPAddress> addresses, Func<IPAddress, CancellationToken, ValueTask<Stream>> connect)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            DateTimeOffset now = _time.GetUtcNow();
            if (_live.TryGetValue(origin, out Pinned? live))
            {
                if (now < live.Expires && live.Serves(addresses))
                {
                    live.Leases++;
                    return new Lease(this, live);
                }

                _live.Remove(origin);
                Retire(live);
            }

            var fresh = new Pinned(addresses, now + Lifetime, connect, _time) { Leases = 1 };
            _live[origin] = fresh;
            return new Lease(this, fresh);
        }
    }

    /// <summary>The handlers handed out now and those that wait for their last answer, for a test.</summary>
    internal (int Live, int Retired) Count
    {
        get
        {
            lock (_gate)
            {
                return (_live.Count, _retired.Count);
            }
        }
    }

    /// <summary>Disposes every handler; an answer that still runs on one ends.</summary>
    public void Dispose()
    {
        Pinned[] all;
        lock (_gate)
        {
            _disposed = true;
            all = [.. _live.Values, .. _retired];
            _live.Clear();
            _retired.Clear();
        }

        foreach (Pinned one in all)
        {
            one.Dispose();
        }
    }

    /// <summary>
    /// The first of <paramref name="addresses"/> to connect (P5): the first is tried at once, each next one when the attempts before it
    /// have run for <see cref="Stagger"/> or have all failed; the first stream that comes about wins, the other attempts are cancelled
    /// and a stream one still makes is closed. When every attempt fails, the first address's failure is the one thrown.
    /// </summary>
    internal static async ValueTask<(Stream Stream, IPAddress Address)> FirstAsync(IReadOnlyList<IPAddress> addresses, Func<IPAddress, CancellationToken, ValueTask<Stream>> connect, TimeProvider time, CancellationToken cancellationToken)
    {
        if (addresses.Count == 1)
        {
            return (await connect(addresses[0], cancellationToken).ConfigureAwait(false), addresses[0]);
        }

        var losers = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = new List<(Task<Stream> Attempt, int Index)>();
        ExceptionDispatchInfo? first = null;
        int next = 0;
        Task wait = Task.CompletedTask;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (next < addresses.Count && (running.Count == 0 || wait.IsCompleted))
                {
                    int index = next++;
                    // Arm the stagger before calling the connector. Its synchronous work counts too.
                    // An older failure must not restart the clock of a newer pending attempt.
                    wait = Task.Delay(next < addresses.Count ? Stagger : Timeout.InfiniteTimeSpan, time, losers.Token);
                    running.Add((connect(addresses[index], losers.Token).AsTask(), index));
                }

                if (running.Count == 0)
                {
                    first!.Throw();
                }

                Task done = await Task.WhenAny([.. running.Select(static one => (Task)one.Attempt), wait]).ConfigureAwait(false);
                if (ReferenceEquals(done, wait))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    continue;
                }

                int at = running.FindIndex(one => ReferenceEquals(one.Attempt, done));
                (Task<Stream> attempt, int position) = running[at];
                running.RemoveAt(at);
                if (attempt.IsCompletedSuccessfully)
                {
                    return (await attempt.ConfigureAwait(false), addresses[position]);
                }

                // Observe every fault, but preserve the error for the first address in resolver order.
                Exception? error = attempt.Exception?.InnerException;
                if (position == 0)
                {
                    first = ExceptionDispatchInfo.Capture(error ?? new OperationCanceledException(cancellationToken));
                }
            }
        }
        finally
        {
            await losers.CancelAsync().ConfigureAwait(false);
            _ = CloseLateAsync([.. running.Select(static one => one.Attempt)], losers);
        }
    }

    /// <summary>
    /// Closes the stream of each attempt that lost and connected all the same, one that failed having nothing to close, and then the
    /// source that cancelled them, once none of them uses its token.
    /// </summary>
    private static async Task CloseLateAsync(Task<Stream>[] attempts, CancellationTokenSource losers)
    {
        // A losing connector may take time to notice cancellation. Close each other stream as it arrives.
        try
        {
            await Task.WhenAll(attempts.Select(CloseOneAsync)).ConfigureAwait(false);
        }
        finally
        {
            losers.Dispose();
        }

        static async Task CloseOneAsync(Task<Stream> attempt)
        {
            try
            {
                Stream late = await attempt.ConfigureAwait(false);
                await late.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception failed) when (failed is not OutOfMemoryException)
            {
                // The winning connection belongs to the caller. A late refusal or close cannot change its outcome.
            }
        }
    }

    private void Retire(Pinned pinned)
    {
        if (pinned.Leases == 0)
        {
            pinned.Dispose();
        }
        else
        {
            pinned.Retired = true;
            _retired.Add(pinned);
        }
    }

    private void Release(Pinned pinned)
    {
        bool dispose;
        lock (_gate)
        {
            pinned.Leases--;
            dispose = pinned.Retired && pinned.Leases == 0 && _retired.Remove(pinned);
        }

        if (dispose)
        {
            pinned.Dispose();
        }
    }

    /// <summary>One lease on a handler, released once.</summary>
    internal sealed class Lease : IDisposable
    {
        private readonly ProviderPool _pool;
        private readonly Pinned _pinned;
        private int _released;

        public Lease(ProviderPool pool, Pinned pinned)
        {
            _pool = pool;
            _pinned = pinned;
        }

        /// <summary>The invoker of the leased handler; disposing it leaves the handler as it is.</summary>
        public HttpMessageInvoker Invoker => _pinned.Invoker;

        /// <summary>The handler the lease is on, for a test.</summary>
        internal object Handler => _pinned;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _pool.Release(_pinned);
            }
        }
    }

    /// <summary>A handler of one origin, pinned to the address its first connection reached.</summary>
    internal sealed class Pinned : IDisposable
    {
        private readonly IReadOnlyList<IPAddress> _addresses;
        private readonly SocketsHttpHandler _handler;
        private IPAddress? _address;

        public Pinned(IReadOnlyList<IPAddress> addresses, DateTimeOffset expires, Func<IPAddress, CancellationToken, ValueTask<Stream>> connect, TimeProvider time)
        {
            _addresses = addresses;
            Expires = expires;
            _handler = new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.None,
                MaxResponseHeadersLength = PinnedHttpEgress.MaxResponseHeadersKiB,
                PreAuthenticate = false,
                Credentials = null,
                ActivityHeadersPropagator = null,
                PooledConnectionLifetime = Lifetime,
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
                ConnectCallback = async (_, token) =>
                {
                    if (Volatile.Read(ref _address) is { } pinned)
                    {
                        return await connect(pinned, token).ConfigureAwait(false);
                    }

                    (Stream stream, IPAddress reached) = await FirstAsync(_addresses, connect, time, token).ConfigureAwait(false);
                    Volatile.Write(ref _address, reached);
                    return stream;
                },
            };
            Invoker = new HttpMessageInvoker(_handler, disposeHandler: false);
        }

        public DateTimeOffset Expires { get; }

        public HttpMessageInvoker Invoker { get; }

        /// <summary>How many leases are out; the pool's lock guards it.</summary>
        public int Leases { get; set; }

        /// <summary>Whether it is no longer handed out; the pool's lock guards it.</summary>
        public bool Retired { get; set; }

        /// <summary>Whether it may serve a request whose resolution checked <paramref name="addresses"/>: its pinned address is among them.</summary>
        public bool Serves(IReadOnlyList<IPAddress> addresses) => Volatile.Read(ref _address) is { } pinned
            ? addresses.Contains(pinned)
            : addresses.Count == _addresses.Count && addresses.All(_addresses.Contains);

        public void Dispose()
        {
            Invoker.Dispose();
            _handler.Dispose();
        }
    }
}
