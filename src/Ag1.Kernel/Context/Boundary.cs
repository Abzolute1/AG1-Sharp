using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Context;

/// <summary>
/// The boundary value of a session's untrusted-content envelopes (design spec §7.9): 128 bits, as 32 hex
/// digits, fixed for the session. It is derived from the session's id with a random key that the Host keeps, so
/// it is the same after a restart without being written anywhere, and nothing outside the Host can know it
/// before a session shows it.
/// </summary>
internal static class Boundary
{
    private const int Bytes = 16;

    public static string For(ReadOnlySpan<byte> key, SessionId sessionId)
    {
        Span<byte> mac = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(sessionId.ToString()), mac);
        return Convert.ToHexStringLower(mac[..Bytes]);
    }
}
