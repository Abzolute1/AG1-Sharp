using Ag1.Domain.Ports;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// What a Host of a parity run is given so that it draws what the installed Host draws from the clock and randomness the same
/// way each time (AC-6.04, plan revision 96): identifiers from 1 up, a wall clock that stands still, and one boundary key.
/// </summary>
/// <param name="Ids">Where its identifiers come from.</param>
/// <param name="Time">Its clock.</param>
/// <param name="BoundaryKey">The key it marks context boundaries with.</param>
internal sealed record HostPins(IIdSource Ids, TimeProvider Time, ReadOnlyMemory<byte> BoundaryKey)
{
    /// <summary>Fresh data at one path across parity runs, owned by the scenario's registered folder.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>
    /// A fresh set whose wall clock stands at <paramref name="at"/>: the same for every run given the same instant. The desktop counts
    /// an approval's expiry down from the Host's time on its own clock, so the instant is the test's start, not a fixed date.
    /// </summary>
    public static HostPins Fresh(DateTimeOffset at) => new(new SequentialIdSource(), new FixedWallClock(at), new byte[32]);
}
