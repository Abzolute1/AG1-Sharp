using System.Security.Cryptography;
using System.Text;

namespace Ag1.Host.Egress;

/// <summary>Identifies the vault value expected by a pending request. Never sent as a header.</summary>
internal static class SecretFingerprint
{
    public static string Of(ReadOnlySpan<char> token)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(token)];
        try
        {
            _ = Encoding.UTF8.GetBytes(token, bytes);
            return Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
        }
        finally
        {
            Array.Clear(bytes);
        }
    }
}
