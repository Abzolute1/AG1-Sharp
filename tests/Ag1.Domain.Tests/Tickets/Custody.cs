using Ag1.Domain.Authority;

namespace Ag1.Domain.Tests.Tickets;

/// <summary>
/// Holds a single-use value so a test can observe it before and after use. Reuse through a custodian's member is
/// exactly the flow the analyzers cannot see, which is why the run-time check exists - and what these tests exercise.
/// </summary>
[TicketCustodian]
internal sealed class Custody<T>(T held)
    where T : class
{
    public T Held { get; } = held;
}
