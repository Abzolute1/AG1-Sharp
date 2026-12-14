namespace Ag1.Domain.Ports;

/// <summary>
/// The only source of new identifiers (design spec CO-7). Production draws UUIDv7 values from the injected
/// clock; tests count upwards so every run produces the same identifiers.
/// </summary>
public interface IIdSource
{
    /// <summary>Returns the next 128-bit identifier value. Safe to call from any thread.</summary>
    UInt128 Next();
}
