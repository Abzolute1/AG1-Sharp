using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Security.Authorization;
using Windows.Win32.System.StationsAndDesktops;

namespace Ag1.Security.Windows.Launching;

/// <summary>Read a station or desktop descriptor while its handle is held. A missing DACL grants access to all.</summary>
internal static unsafe class WindowObjectAccess
{
    public static (RawAcl List, bool Protected) Read(SafeHandle handle, string what)
    {
        WIN32_ERROR read = PInvoke.GetSecurityInfo(handle, SE_OBJECT_TYPE.SE_WINDOW_OBJECT,
            OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION, out _, out _, out ACL* dacl, out _, out PSECURITY_DESCRIPTOR descriptor);
        if (read != WIN32_ERROR.NO_ERROR)
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, $"GetSecurityInfo({what})", (int)read);
        }

        using var memory = new LocalFreeSafeHandle((nint)descriptor.Value);
        return Snapshot(descriptor, dacl, what);
    }

    internal static (RawAcl List, bool Protected) Snapshot(PSECURITY_DESCRIPTOR descriptor, ACL* dacl, string what)
    {
        if (descriptor.Value is null || dacl is null || dacl->AclSize < sizeof(ACL))
        {
            throw new ContainmentException(ErrorCodes.ContainmentSetupFailed, $"Windows did not return a usable access list for {what}.");
        }

        if (!PInvoke.GetSecurityDescriptorControl(descriptor, out ushort control, out _))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, $"GetSecurityDescriptorControl({what})");
        }

        return (new RawAcl(new ReadOnlySpan<byte>(dacl, dacl->AclSize).ToArray(), 0), (control & (ushort)SECURITY_DESCRIPTOR_CONTROL.SE_DACL_PROTECTED) != 0);
    }

    public static string Name(SafeHandle station)
    {
        Span<char> name = stackalloc char[256];
        name.Clear();
        if (!PInvoke.GetUserObjectInformation(station, USER_OBJECT_INFORMATION_INDEX.UOI_NAME, MemoryMarshal.AsBytes(name)))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "GetUserObjectInformationW");
        }

        int end = name.IndexOf('\0');
        return end > 0
            ? new string(name[..end])
            : throw new ContainmentException(ErrorCodes.ContainmentSetupFailed, "Windows did not return a complete window station name.");
    }
}
