using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// Acts as another user without making one (design spec AC-3.14, revision 19, S-P3-46): a thread impersonates a
/// restricted copy of this process's token in which the user's SID is deny-only (<c>CreateRestrictedToken</c>), so
/// an access list that grants only the user grants that thread nothing. Measured on 26200 (M5 of
/// design notes): a user-only pipe answers 5. Nothing on the machine changes. The calls
/// are declared by hand, as B-P4-03 allows for a test component.
/// </summary>
internal static partial class OtherUser
{
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenImpersonate = 0x0004;
    private const uint TokenQuery = 0x0008;
    private const uint GenericReadWrite = 0xC000_0000;
    private const uint OpenExisting = 3;

    /// <summary>Opens the pipe <paramref name="name"/> for reading and writing as the other user: the Win32 status, 0 when it opened.</summary>
    public static int OpenPipe(string name)
    {
        using SafeAccessTokenHandle restricted = RestrictedToken();
        int status = -1;
        var thread = new Thread(() =>
        {
            if (!ImpersonateLoggedOnUser(restricted))
            {
                status = -Marshal.GetLastPInvokeError();
                return;
            }

            try
            {
                status = Open(name);
            }
            finally
            {
                RevertToSelf();
            }
        });
        thread.Start();
        thread.Join();
        return status;
    }

    /// <summary>The same open as this process's own user: the control.</summary>
    public static int OpenPipeAsSelf(string name) => Open(name);

    private static int Open(string name)
    {
        using SafeFileHandle pipe = CreateFileW(@"\\.\pipe\" + name, GenericReadWrite, 0, 0, OpenExisting, 0, 0);
        return pipe.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
    }

    private static unsafe SafeAccessTokenHandle RestrictedToken()
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        byte[] sid = new byte[self.User!.BinaryLength];
        self.User.GetBinaryForm(sid, 0);
        if (!OpenProcessToken(GetCurrentProcess(), TokenDuplicate | TokenQuery | TokenImpersonate, out SafeAccessTokenHandle token))
        {
            throw new InvalidOperationException($"OpenProcessToken failed ({Marshal.GetLastPInvokeError()})");
        }

        using (token)
        {
            fixed (byte* user = sid)
            {
                SidAndAttributes[] disable = [new SidAndAttributes((nint)user, 0)];
                return CreateRestrictedToken(token, 0, 1, disable, 0, 0, 0, 0, out SafeAccessTokenHandle restricted)
                    ? restricted
                    : throw new InvalidOperationException($"CreateRestrictedToken failed ({Marshal.GetLastPInvokeError()})");
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SidAndAttributes(nint sid, uint attributes)
    {
        public readonly nint Sid = sid;
        public readonly uint Attributes = attributes;
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetCurrentProcess();

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateRestrictedToken(SafeAccessTokenHandle existing, uint flags, uint disableCount, [In] SidAndAttributes[] disable, uint deleteCount, nint delete, uint restrictCount, nint restrict, out SafeAccessTokenHandle created);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ImpersonateLoggedOnUser(SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RevertToSelf();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
}
