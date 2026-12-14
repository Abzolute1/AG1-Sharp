using System.Security.Cryptography;

namespace Ag1.Domain.Ports;

/// <summary>Production randomness: the operating system's cryptographic generator.</summary>
public sealed class CryptoRandomSource : IRandomSource
{
    /// <inheritdoc />
    public void Fill(Span<byte> destination) => RandomNumberGenerator.Fill(destination);
}
