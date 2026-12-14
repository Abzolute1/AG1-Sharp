using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Ag1.Security.Windows.Profiles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Security.Authorization;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// One deny entry on the user's interactive window station <c>WinSta0</c> for the toolchain capability, which every tier holds
/// (audit 2026-12-02, C5; blocker B-P4-05, the owner's decision of 2026-11-17): a contained process runs on a station of the
/// containers' own, and this entry keeps it from moving back onto the user's, where the screen is read through the station's
/// <c>WINSTA_READSCREEN</c>. It changes a system object of the user's session, so it is behind
/// <see cref="ContainmentOptions.DenyUserStation"/>, off by default. Only AG1's exact entry is ever added or removed; the
/// station's descriptor is never written back as a whole, so nothing else on it is touched.
/// </summary>
internal static unsafe class UserStationDeny
{
    /// <summary>Every right on a window station, standard rights included.</summary>
    public const int Denied = 0x000F_037F;

    private const uint ReadControl = 0x0002_0000;
    private const uint WriteDac = 0x0004_0000;

    /// <summary>The SID the entry names: the toolchain capability's, never a generic one.</summary>
    public static string Sid => CapabilitySids.Derive(CapabilityNames.Toolchain);

    /// <summary>Whether <c>WinSta0</c> holds AG1's exact entry; false when it cannot be read.</summary>
    public static bool IsPresent()
    {
        try
        {
            return Change(add: null);
        }
        catch (ContainmentException)
        {
            return false;
        }
    }

    /// <summary>Adds the entry when it is missing and reads it back.</summary>
    /// <exception cref="ContainmentException">It could not be added or was not there when read back.</exception>
    public static void Require()
    {
        if (!IsPresent())
        {
            Change(add: true);
        }

        if (!IsPresent())
        {
            throw new ContainmentException(ErrorCodes.ContainmentVerificationFailed, "The deny entry for AG1's containers on the user's window station could not be read back; nothing is started.");
        }
    }

    /// <summary>Removes AG1's exact entry, and only it; returns whether there was one.</summary>
    public static bool Remove() => Change(add: false);

    /// <summary>With <paramref name="add"/> null, reads; true adds the entry first in the list, false removes it. Returns whether it was there before.</summary>
    private static bool Change(bool? add)
    {
        using CloseWindowStationSafeHandle station = PInvoke.OpenWindowStation("WinSta0", false, ReadControl | (add is null ? 0 : WriteDac));
        if (station.IsInvalid)
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "OpenWindowStationW(WinSta0)");
        }

        var handle = new HANDLE(station.DangerousGetHandle());
        PSECURITY_DESCRIPTOR descriptor;
        ACL* dacl;
        WIN32_ERROR read = PInvoke.GetSecurityInfo(handle, SE_OBJECT_TYPE.SE_WINDOW_OBJECT, OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION, null, null, &dacl, null, &descriptor);
        if (read != WIN32_ERROR.NO_ERROR)
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "GetSecurityInfo(WinSta0)", (int)read);
        }

        RawAcl list;
        try
        {
            byte[] bytes = new byte[dacl->AclSize];
            new ReadOnlySpan<byte>(dacl, bytes.Length).CopyTo(bytes);
            list = new RawAcl(bytes, 0);
        }
        finally
        {
            PInvoke.LocalFree((HLOCAL)descriptor.Value);
        }

        var sid = new SecurityIdentifier(Sid);
        int[] ours = [.. Enumerable.Range(0, list.Count).Where(index => list[index] is CommonAce { AceQualifier: AceQualifier.AccessDenied, AccessMask: Denied, AceFlags: AceFlags.None } ace && ace.SecurityIdentifier == sid)];
        bool present = ours.Length > 0;
        if (add is null || add == present)
        {
            return present;
        }

        if (add == true)
        {
            list.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessDenied, Denied, sid, isCallback: false, opaque: null));
        }
        else
        {
            foreach (int index in ours.Reverse())
            {
                list.RemoveAce(index);
            }
        }

        byte[] written = new byte[list.BinaryLength];
        list.GetBinaryForm(written, 0);
        fixed (byte* bytes = written)
        {
            WIN32_ERROR set = PInvoke.SetSecurityInfo(handle, SE_OBJECT_TYPE.SE_WINDOW_OBJECT, OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION, default, default, (ACL*)bytes, null);
            if (set != WIN32_ERROR.NO_ERROR)
            {
                throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "SetSecurityInfo(WinSta0)", (int)set);
            }
        }

        return present;
    }
}
