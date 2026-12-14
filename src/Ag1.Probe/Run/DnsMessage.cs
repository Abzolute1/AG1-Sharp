using System.Buffers.Binary;
using System.Text;

namespace Ag1.Probe.Run;

/// <summary>
/// The one DNS message the probe writes itself (contract 9, revision 16, row S-P2-04): a standard query, recursion
/// desired, for the A record of one name. It is what a program with its own resolver sends, bypassing the system's.
/// </summary>
internal static class DnsMessage
{
    private const int HeaderBytes = 12;
    private const ushort Identifier = 0x4147;
    private const ushort RecursionDesired = 0x0100;
    private const ushort TypeA = 1;
    private const ushort ClassInternet = 1;

    /// <summary>A query for the A record of <paramref name="name"/>, whose labels are ASCII of at most 63 characters each.</summary>
    public static byte[] QueryFor(string name)
    {
        string[] labels = name.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length == 0 || labels.Any(static label => label.Length > 63 || !Ascii.IsValid(label)))
        {
            throw new ArgumentException($"'{name}' cannot be written as a DNS name.", nameof(name));
        }

        int nameBytes = labels.Sum(static label => label.Length + 1) + 1;
        byte[] query = new byte[HeaderBytes + nameBytes + 4];
        BinaryPrimitives.WriteUInt16BigEndian(query, Identifier);
        BinaryPrimitives.WriteUInt16BigEndian(query.AsSpan(2), RecursionDesired);
        BinaryPrimitives.WriteUInt16BigEndian(query.AsSpan(4), 1);
        int at = HeaderBytes;
        foreach (string label in labels)
        {
            query[at++] = (byte)label.Length;
            at += Encoding.ASCII.GetBytes(label, query.AsSpan(at));
        }

        query[at++] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(query.AsSpan(at), TypeA);
        BinaryPrimitives.WriteUInt16BigEndian(query.AsSpan(at + 2), ClassInternet);
        return query;
    }
}
