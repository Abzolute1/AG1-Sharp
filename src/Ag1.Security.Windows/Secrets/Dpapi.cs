using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Ag1.Security.Windows.Secrets;

/// <summary>
/// DPAPI for this user (plan revision 90, C35): the ciphertext opens only for the same Windows user on this machine, and
/// only with the same entropy. Nothing is ever shown: a call that would ask is refused.
/// </summary>
internal static unsafe class Dpapi
{
    /// <summary>The ciphertext of <paramref name="plain"/>.</summary>
    public static byte[] Protect(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> entropy) => Run(plain, entropy, protect: true);

    /// <summary>The plaintext of <paramref name="cipher"/>; the caller clears it.</summary>
    /// <exception cref="Domain.Errors.Ag1Exception"><c>VaultFailed</c>: another user, machine or entropy made it.</exception>
    public static byte[] Unprotect(ReadOnlySpan<byte> cipher, ReadOnlySpan<byte> entropy) => Run(cipher, entropy, protect: false);

    private static byte[] Run(ReadOnlySpan<byte> input, ReadOnlySpan<byte> entropy, bool protect)
    {
        NativeMethods.DataBlob output = default;
        fixed (byte* data = input)
        fixed (byte* salt = entropy)
        {
            var dataIn = new NativeMethods.DataBlob { Size = (uint)input.Length, Data = data };
            var extra = new NativeMethods.DataBlob { Size = (uint)entropy.Length, Data = salt };
            bool done = protect
                ? NativeMethods.CryptProtectData(&dataIn, null, &extra, null, null, NativeMethods.CryptProtectUiForbidden, &output)
                : NativeMethods.CryptUnprotectData(&dataIn, null, &extra, null, null, NativeMethods.CryptProtectUiForbidden, &output);
            if (!done)
            {
                throw CredentialStore.Failure(protect ? "CryptProtectData" : "CryptUnprotectData", Marshal.GetLastPInvokeError());
            }
        }

        try
        {
            var result = new Span<byte>(output.Data, checked((int)output.Size));
            byte[] copy = result.ToArray();
            CryptographicOperations.ZeroMemory(result);
            return copy;
        }
        finally
        {
            NativeMethods.LocalFree(output.Data);
        }
    }
}
