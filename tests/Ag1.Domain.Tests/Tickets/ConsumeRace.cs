using Ag1.Domain.Authority;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Tests.Tickets;

/// <summary>
/// Holds one single-use value while many threads race to use it. A custodian type is the sanctioned place to
/// keep such a value in a field (AG1002).
/// </summary>
[TicketCustodian]
internal sealed class ConsumeRace
{
    private readonly AuthorityTicket? _ticket;
    private readonly ApprovalGrant? _grant;
    private int _successes;
    private int _alreadyConsumed;

    public ConsumeRace(AuthorityTicket ticket) => _ticket = ticket;

    public ConsumeRace(ApprovalGrant grant) => _grant = grant;

    public int Successes => _successes;

    public int AlreadyConsumed => _alreadyConsumed;

    /// <summary>Starts <paramref name="threads"/> threads that all call <c>Consume</c> at the same instant.</summary>
    public async Task RunAsync(int threads)
    {
        using var ready = new CountdownEvent(threads);
        using var start = new ManualResetEventSlim(initialState: false);
        Task[] racers =
        [
            .. Enumerable.Range(0, threads).Select(_ => Task.Factory.StartNew(
                () =>
                {
                    ready.Signal();
                    start.Wait();
                    Attempt();
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default)),
        ];

        ready.Wait();
        start.Set();
        await Task.WhenAll(racers);
    }

    private void Attempt()
    {
        try
        {
            _ticket?.Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Issued);
            _grant?.Consume(AuthorityFixture.Epoch, AuthorityFixture.Binding, AuthorityFixture.Issued);
            Interlocked.Increment(ref _successes);
        }
        catch (AuthorityException error) when (error.Code == ErrorCodes.TicketAlreadyConsumed || error.Code == ErrorCodes.ApprovalAlreadyConsumed)
        {
            Interlocked.Increment(ref _alreadyConsumed);
        }
    }
}
