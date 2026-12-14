using System.Buffers.Binary;

namespace Ag1.Domain.Ports;

/// <summary>
/// Production identifier source: a UUIDv7 stamped with the injected clock, so identifiers sort by creation time
/// to millisecond resolution (design spec §7.11).
/// </summary>
public sealed class UuidV7IdSource : IIdSource
{
    private readonly TimeProvider _time;

    /// <summary>Creates a source that reads <paramref name="time"/>.</summary>
    public UuidV7IdSource(TimeProvider time) => _time = time;

    /// <inheritdoc />
    public UInt128 Next()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.CreateVersion7(_time.GetUtcNow()).TryWriteBytes(bytes, bigEndian: true, out _);
        return BinaryPrimitives.ReadUInt128BigEndian(bytes);
    }
}
