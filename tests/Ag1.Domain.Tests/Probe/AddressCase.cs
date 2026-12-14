using System.Buffers.Binary;
using System.Net;

namespace Ag1.Domain.Tests.Probe;

/// <summary>
/// One generated address, made from a seed alone so that a failing case can be made again. A fifth of the
/// cases are any IPv4 address, a fifth any IPv6 address, and the rest are aimed: at the edges and the inside of
/// a range of the table, and at IPv6 addresses that carry an IPv4 address inside them.
/// </summary>
public sealed record AddressCase(int Seed)
{
    /// <summary>The address this case stands for.</summary>
    public IPAddress Address => (Draw(0) % 5) switch
    {
        0 => new IPAddress(Bytes(4, 1)),
        1 => new IPAddress(Bytes(16, 1)),
        2 => Around(EgressTable.Ranges.Where(static range => range.Width == 32).ToArray()),
        3 => Around(EgressTable.Ranges.Where(static range => range.Width == 128).ToArray()),
        _ => Carrier(),
    };

    /// <inheritdoc />
    public override string ToString() => $"seed {Seed}: {Address}";

    /// <summary>The first or last address of a range, the one before or after it, or one inside it.</summary>
    private IPAddress Around(EgressTable.Range[] ranges)
    {
        EgressTable.Range range = ranges[(int)(Draw(1) % (ulong)ranges.Length)];
        UInt128 span = range.Last - range.First;
        UInt128 limit = range.Width == 32 ? uint.MaxValue : UInt128.MaxValue;
        UInt128 value = (Draw(2) % 5) switch
        {
            0 => range.First,
            1 => range.Last,
            2 => range.First == UInt128.Zero ? range.First : range.First - 1,
            3 => range.Last == limit ? range.Last : range.Last + 1,
            _ => range.First + (span == UInt128.Zero ? UInt128.Zero : new UInt128(Draw(3), Draw(4)) % (span + 1)),
        };
        return EgressTable.ToAddress(value, range.Width);
    }

    /// <summary>An IPv6 address with an IPv4 address inside: mapped, NAT64, 6to4, Teredo, or the deprecated compatible form.</summary>
    private IPAddress Carrier()
    {
        byte[] inner = Bytes(4, 2);
        byte[] bytes = new byte[16];
        switch (Draw(1) % 5)
        {
            case 0:
                bytes[10] = 0xFF;
                bytes[11] = 0xFF;
                inner.CopyTo(bytes, 12);
                break;
            case 1:
                bytes[1] = 0x64;
                bytes[2] = 0xFF;
                bytes[3] = 0x9B;
                inner.CopyTo(bytes, 12);
                break;
            case 2:
                bytes[0] = 0x20;
                bytes[1] = 0x02;
                inner.CopyTo(bytes, 2);
                break;
            case 3:
                bytes[0] = 0x20;
                bytes[1] = 0x01;
                inner.CopyTo(bytes, 4);
                Bytes(8, 3).CopyTo(bytes, 8);
                break;
            default:
                inner.CopyTo(bytes, 12);
                break;
        }

        return new IPAddress(bytes);
    }

    private byte[] Bytes(int count, int stream)
    {
        byte[] bytes = new byte[count];
        Span<byte> word = stackalloc byte[8];
        for (int index = 0; index < count; index += 8)
        {
            BinaryPrimitives.WriteUInt64BigEndian(word, Draw((stream * 16) + (index / 8)));
            word[..Math.Min(8, count - index)].CopyTo(bytes.AsSpan(index));
        }

        return bytes;
    }

    /// <summary>The <paramref name="index"/>-th number of this case: SplitMix64 over the seed.</summary>
    private ulong Draw(int index)
    {
        unchecked
        {
            ulong x = ((ulong)(uint)Seed << 32) + (ulong)index + 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
}
