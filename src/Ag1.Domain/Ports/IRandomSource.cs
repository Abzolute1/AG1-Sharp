namespace Ag1.Domain.Ports;

/// <summary>
/// The only source of randomness (design spec CO-7). Production uses the operating system's generator;
/// tests use a seeded generator.
/// </summary>
public interface IRandomSource
{
    /// <summary>Fills <paramref name="destination"/> with random bytes. Safe to call from any thread.</summary>
    void Fill(Span<byte> destination);
}
