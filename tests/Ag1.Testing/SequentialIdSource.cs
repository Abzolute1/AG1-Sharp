using Ag1.Domain.Ports;

namespace Ag1.Testing;

/// <summary>Deterministic identifier source: 1, 2, 3, ... so every test run produces the same identifiers.</summary>
public sealed class SequentialIdSource : IIdSource
{
    private long _next;

    /// <summary>Creates a source whose first value is <paramref name="first"/>.</summary>
    public SequentialIdSource(long first = 1) => _next = first - 1;

    /// <inheritdoc />
    public UInt128 Next() => (UInt128)Interlocked.Increment(ref _next);
}
