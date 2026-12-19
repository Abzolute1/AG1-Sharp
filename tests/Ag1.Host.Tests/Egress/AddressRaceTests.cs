using System.Net;
using Ag1.Host.Egress;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Egress;

/// <summary>Control attempt completion and elapsed time independently. No sockets or real delays.</summary>
public sealed class AddressRaceTests
{
    private static readonly IPAddress First = IPAddress.Parse("192.0.2.1");
    private static readonly IPAddress Second = IPAddress.Parse("192.0.2.2");
    private static readonly IPAddress Third = IPAddress.Parse("192.0.2.3");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Time_spent_starting_the_first_connection_counts_toward_the_stagger()
    {
        var time = new FakeTimeProvider();
        var first = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<IPAddress>();
        using var winner = new MemoryStream();
        ValueTask<Stream> Connect(IPAddress address, CancellationToken _)
        {
            calls.Add(address);
            if (address.Equals(First))
            {
                time.Advance(ProviderPool.Stagger);
                return new ValueTask<Stream>(first.Task);
            }

            return ValueTask.FromResult<Stream>(winner);
        }

        Task<(Stream Stream, IPAddress Address)> race = ProviderPool.FirstAsync([First, Second], Connect, time, Ct).AsTask();
        // Resolve the outstanding attempt even on a regression so the test cannot hang.
        bool joined = calls.Count == 2;
        first.SetException(new IOException("The first address failed later."));
        (Stream stream, IPAddress reached) = await race.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.True(joined, "The next address should start after the stagger without waiting for the first to fail.");
        Assert.Same(winner, stream);
        Assert.Equal(Second, reached);
    }

    [Fact]
    public async Task A_failure_does_not_advance_the_stagger_of_an_attempt_still_in_progress()
    {
        var time = new FakeTimeProvider();
        var first = new TaskCompletionSource<Stream>();
        var second = new TaskCompletionSource<Stream>();
        var calls = new List<IPAddress>();
        using var winner = new MemoryStream();
        ValueTask<Stream> Connect(IPAddress address, CancellationToken _)
        {
            calls.Add(address);
            return address.Equals(First) ? new(first.Task) : address.Equals(Second) ? new(second.Task) : ValueTask.FromResult<Stream>(winner);
        }

        Task<(Stream Stream, IPAddress Address)> race = ProviderPool.FirstAsync([First, Second, Third], Connect, time, Ct).AsTask();
        time.Advance(ProviderPool.Stagger);
        first.SetException(new IOException("first"));
        bool held = !calls.Contains(Third);
        second.SetException(new IOException("second"));
        Assert.Same(winner, (await race.WaitAsync(TimeSpan.FromSeconds(5), Ct)).Stream);
        Assert.True(held);
    }

    [Fact]
    public async Task If_the_second_failure_arrives_first_the_error_describes_the_first_address()
    {
        var time = new FakeTimeProvider();
        var first = new TaskCompletionSource<Stream>();
        var second = new TaskCompletionSource<Stream>();
        var expected = new IOException("first address");
        ValueTask<Stream> Connect(IPAddress address, CancellationToken _) =>
            new(address.Equals(First) ? first.Task : second.Task);

        Task<(Stream Stream, IPAddress Address)> race = ProviderPool.FirstAsync([First, Second], Connect, time, Ct).AsTask();
        time.Advance(ProviderPool.Stagger);
        second.SetException(new IOException("second address"));
        first.SetException(expected);
        Assert.Same(expected, await Assert.ThrowsAsync<IOException>(() => race));
    }

    [Fact]
    public async Task A_late_stream_is_closed_even_when_an_earlier_loser_has_not_noticed_cancellation()
    {
        var time = new FakeTimeProvider();
        var first = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var winner = new MemoryStream();
        using var late = new LateStream();
        ValueTask<Stream> Connect(IPAddress address, CancellationToken _)
        {
            time.Advance(ProviderPool.Stagger);
            return address.Equals(First) ? new(first.Task) : address.Equals(Second) ? new(second.Task) : ValueTask.FromResult<Stream>(winner);
        }

        try
        {
            var race = ProviderPool.FirstAsync([First, Second, Third], Connect, time, Ct).AsTask();
            Assert.Same(winner, (await race.WaitAsync(TimeSpan.FromSeconds(5), Ct)).Stream);
            second.SetResult(late);
            await late.Closed.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.False(late.CanRead);
            Assert.True(winner.CanRead);
        }
        finally
        {
            first.TrySetCanceled(Ct);
            second.TrySetCanceled(Ct);
        }
    }

    private sealed class LateStream : MemoryStream
    {
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Closed.TrySetResult();
        }
    }
}
