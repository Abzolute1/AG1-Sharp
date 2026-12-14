using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ag1.Domain.Errors;

namespace Ag1.Security.Windows.Secrets;

/// <summary>
/// Generic credentials of the Windows Credential Manager, kept on this machine for this user (plan revision 90, C35).
/// What is read is copied out and the system's buffer cleared before it is freed.
/// </summary>
internal static unsafe class CredentialStore
{
    /// <summary>The largest value kept here; the vault keeps a larger one in the journal, protected by DPAPI.</summary>
    public const int MaxBlob = 2_048;

    private const string Comment = "AG1 Sharp vault";

    /// <summary>The longest a call waits for the gate.</summary>
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    // Every call is made alone, among the threads of this process and every other AG1 Sharp process of this Windows session (a
    // production and a dev Host, a test run). Seen 2026-12-10 on Windows 11 10.0.26300: generic credentials written, read and deleted
    // from several threads or processes at once were sometimes lost after their write succeeded, absent to a read just after their own
    // write, missing from a listing, or back after their delete succeeded (and a test's Host lost a key it had just set). Made one at a
    // time, none was. A program other than AG1 Sharp is not held off by this. A call took at most about 150 ms while others waited
    // (measured that day); a call that waits longer than Wait goes ahead without the gate rather than hang the vault.
    // Declared after Wait, which it reads as it is made.
    private static readonly CredentialGate Gate = new(GateName, Wait);

    /// <summary>The name of the gate every AG1 Sharp process shares.</summary>
    internal const string GateName = @"Local\AG1Sharp.CredentialStore";

    /// <summary>Stores <paramref name="value"/> under <paramref name="target"/>, replacing any.</summary>
    public static void Write(string target, ReadOnlySpan<byte> value)
    {
        using CredentialGate.Held held = Gate.Enter();
        WriteAlone(target, value);
    }

    /// <summary>A copy of the value under <paramref name="target"/>, or null when there is none. The caller clears it.</summary>
    public static byte[]? Read(string target)
    {
        using CredentialGate.Held held = Gate.Enter();
        return ReadAlone(target);
    }

    /// <summary>Removes the value under <paramref name="target"/>; false when there was none.</summary>
    public static bool Delete(string target)
    {
        using CredentialGate.Held held = Gate.Enter();
        return DeleteAlone(target);
    }

    /// <summary>The targets that match <paramref name="filter"/>, which may end in <c>*</c>.</summary>
    public static IReadOnlyList<string> List(string filter)
    {
        using CredentialGate.Held held = Gate.Enter();
        return ListAlone(filter);
    }

    private static void WriteAlone(string target, ReadOnlySpan<byte> value)
    {
        fixed (char* name = target)
        fixed (char* comment = Comment)
        fixed (byte* blob = value)
        {
            var credential = new NativeMethods.Credential
            {
                Type = NativeMethods.CredTypeGeneric,
                TargetName = name,
                Comment = comment,
                CredentialBlobSize = (uint)value.Length,
                CredentialBlob = blob,
                Persist = NativeMethods.CredPersistLocalMachine,
            };
            if (!NativeMethods.CredWrite(&credential, 0))
            {
                throw Failure("CredWriteW", Marshal.GetLastPInvokeError());
            }
        }
    }

    private static byte[]? ReadAlone(string target)
    {
        NativeMethods.Credential* found;
        fixed (char* name = target)
        {
            if (!NativeMethods.CredRead(name, NativeMethods.CredTypeGeneric, 0, &found))
            {
                int error = Marshal.GetLastPInvokeError();
                return error == NativeMethods.ErrorNotFound ? null : throw Failure("CredReadW", error);
            }
        }

        try
        {
            var blob = new Span<byte>(found->CredentialBlob, checked((int)found->CredentialBlobSize));
            byte[] copy = blob.ToArray();
            CryptographicOperations.ZeroMemory(blob);
            return copy;
        }
        finally
        {
            NativeMethods.CredFree(found);
        }
    }

    private static bool DeleteAlone(string target)
    {
        fixed (char* name = target)
        {
            if (NativeMethods.CredDelete(name, NativeMethods.CredTypeGeneric, 0))
            {
                return true;
            }
        }

        int error = Marshal.GetLastPInvokeError();
        return error == NativeMethods.ErrorNotFound ? false : throw Failure("CredDeleteW", error);
    }

    private static List<string> ListAlone(string filter)
    {
        uint count;
        NativeMethods.Credential** found;
        fixed (char* pattern = filter)
        {
            if (!NativeMethods.CredEnumerate(pattern, 0, &count, &found))
            {
                int error = Marshal.GetLastPInvokeError();
                return error == NativeMethods.ErrorNotFound ? [] : throw Failure("CredEnumerateW", error);
            }
        }

        try
        {
            var targets = new List<string>(checked((int)count));
            for (uint index = 0; index < count; index++)
            {
                targets.Add(new string(found[index]->TargetName));
            }

            return targets;
        }
        finally
        {
            NativeMethods.CredFree(found);
        }
    }

    /// <summary>The vault's error for a Windows call that failed.</summary>
    internal static Ag1Exception Failure(string function, int error) =>
        new(ErrorCodes.VaultFailed, string.Create(CultureInfo.InvariantCulture, $"{function} failed with error {error} (0x{error:X8})."));
}
