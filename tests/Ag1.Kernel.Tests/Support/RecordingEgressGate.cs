using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A stand-in for the Host's egress service (design spec §7.6, "Component"): it remembers every grant it was
/// opened with, lets a test make requests through the open operation's ledger as the Host would, and keeps the
/// Host's promise when it is closed: every request still open is recorded as failed before the closing ends.
/// </summary>
internal sealed class RecordingEgressGate : IEgressGate
{
    /// <summary>What the Host records for a request stopped because its operation ended.</summary>
    public const string Stopped = "AG1-EGR-010";

    private readonly Lock _gate = new();
    private readonly List<EgressGrant> _grants = [];
    private readonly HashSet<int> _open = [];
    private IEgressLedger? _ledger;

    /// <summary>Every grant the gate was opened with, in order.</summary>
    public IReadOnlyList<EgressGrant> Grants
    {
        get
        {
            lock (_gate)
            {
                return [.. _grants];
            }
        }
    }

    /// <summary>How often an opened gate was closed again.</summary>
    public int Closed { get; private set; }

    /// <summary>Whether a gate is open right now.</summary>
    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return _ledger is not null;
            }
        }
    }

    public IAsyncDisposable Open(EgressGrant grant, IEgressLedger ledger)
    {
        lock (_gate)
        {
            Assert.Null(_ledger);
            _grants.Add(grant);
            _ledger = ledger;
        }

        return new Closing(this);
    }

    /// <summary>Records a request of the open operation and leaves it open; returns its number.</summary>
    public async Task<int> RequestAsync(string origin)
    {
        int seq = await Ledger().RequestedAsync("GET", origin, Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(origin + "/")), 0, null);
        lock (_gate)
        {
            _open.Add(seq);
        }

        return seq;
    }

    /// <summary>Records that a request of the open operation came back complete.</summary>
    public async Task CompleteAsync(int seq, string origin)
    {
        await Ledger().CompletedAsync(seq, origin, 200, "203.0.113.7", Sha256Digest.Compute("page"u8), 4, truncated: false);
        lock (_gate)
        {
            _open.Remove(seq);
        }
    }

    private IEgressLedger Ledger()
    {
        lock (_gate)
        {
            return _ledger ?? throw new InvalidOperationException("No gate is open.");
        }
    }

    private async ValueTask CloseAsync()
    {
        IEgressLedger ledger;
        int[] open;
        lock (_gate)
        {
            ledger = _ledger!;
            open = [.. _open.Order()];
            _open.Clear();
        }

        foreach (int seq in open)
        {
            await ledger.FailedAsync(seq, Stopped);
        }

        lock (_gate)
        {
            _ledger = null;
            Closed++;
        }
    }

    private sealed class Closing(RecordingEgressGate owner) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => owner.CloseAsync();
    }
}
