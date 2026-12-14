using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Ag1.Security.Windows.Profiles;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Security.Authorization;
using Windows.Win32.System.StationsAndDesktops;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The window station and desktop every contained process runs on (audit 2026-12-02, C5; blocker B-P4-05): not the user's
/// interactive <c>WinSta0</c>, and a desktop of the Host's own. Nothing on them is ever shown, so there is no screen to read and no
/// input to poll. Created once per process; children of a contained process start on the same desktop.
/// <para>
/// The station is not the Host's own (measured 2026-12-03). <c>CreateWindowStation</c> with no name gives the sign-in's one
/// <c>Service-0x0-&lt;logon id&gt;$</c>, which every program that asks for an unnamed station shares (the browsers' and Electron
/// apps' sandboxes do), and a user may not create a named one (error 5). Only the first program of the sign-in to ask creates it,
/// with its own access list; every later one, the Host almost always, opens it as it is, and the list passed here is not applied.
/// On the owner's PC it held Windows' own list, which lets every AppContainer enumerate it and read its attributes. Its clipboard
/// and its global atoms are therefore shared with every other sandbox on it, which is why a contained process may use neither:
/// every contained job carries all eight user-interface restrictions, read back at each launch (<see cref="JobLimits.AllUiRestrictions"/>),
/// among them no reading or writing of the clipboard, an atom table of the job's own, and no use of another job's windows. The Host
/// itself never touches a clipboard (a source rule holds it to that), so nothing of AG1's is ever put on this station's.
/// </para>
/// <para>
/// The desktop is always the Host's own, because it is always created here, with a name of this process: its list admits the system,
/// the user's logon session, and the containers through the toolchain capability, which every tier holds (the owner's decision of
/// 2026-11-17: AG1's entries name that capability and nothing generic). A container may create windows and read and write objects on
/// it; it may not hook, record or play back input, or switch desktops. A test reads the list back.
/// </para>
/// </summary>
internal sealed unsafe class ContainerDesktop
{
    /// <summary>What the containers may do on the station: enumerate its desktops, read its attributes, use its global atoms, read its access list.</summary>
    private const uint StationRights = 0x0001 | 0x0002 | 0x0020 | 0x0002_0000;

    /// <summary>
    /// What the containers may do on the desktop: read, create windows and menus, enumerate, write objects, read its access list;
    /// never <c>DESKTOP_HOOKCONTROL</c>, <c>DESKTOP_JOURNALRECORD</c>, <c>DESKTOP_JOURNALPLAYBACK</c> or <c>DESKTOP_SWITCHDESKTOP</c>.
    /// </summary>
    private const uint DesktopRights = 0x0001 | 0x0002 | 0x0004 | 0x0040 | 0x0080 | 0x0002_0000;

    private const uint StationAllAccess = 0x000F_037F;
    private const uint DesktopAllAccess = 0x000F_01FF;

    /// <summary>
    /// The heap of the desktop. Measured 2026-12-03 (see <see cref="SystemResources"/>): the session held 4,948 desktops at 768 KB,
    /// 1 MB and 4 MB alike, and one 768 KB desktop ran 600 console tools, 300 Node processes or 400 processes with a window at once,
    /// so the heap is not what runs out. 4 MB, the interactive desktop's figure divided by five, keeps room for MSBuild nodes and
    /// test hosts; the address space is reserved, not committed, until the desktop's processes use it.
    /// </summary>
    private const uint HeapKilobytes = 4096;

    private static readonly Lock Creating = new();
    private static ContainerDesktop? _shared;

    private readonly CloseWindowStationSafeHandle _station;
    private readonly CloseDesktopSafeHandle _desktop;

    private ContainerDesktop(CloseWindowStationSafeHandle station, CloseDesktopSafeHandle desktop, string name)
    {
        _station = station;
        _desktop = desktop;
        Name = name;
    }

    /// <summary>The desktop as <c>lpDesktop</c> names it: <c>&lt;station&gt;\&lt;desktop&gt;</c>.</summary>
    public string Name { get; }

    /// <summary>
    /// The process's container desktop, created by the first contained launch and kept for the life of the process (Windows
    /// destroys it when the process ends and its last contained process has ended). A failure fails that launch and is not kept:
    /// the next launch tries again, so a moment without resources does not disable containment for the rest of the process.
    /// </summary>
    /// <exception cref="ContainmentException">The station or the desktop could not be created.</exception>
    public static ContainerDesktop ForProcess()
    {
        lock (Creating)
        {
            try
            {
                return _shared ??= Create();
            }
            catch (ContainmentException failure)
            {
                // The resource failure keeps its own words; it already says that nothing was run.
                throw SystemResources.IsExhausted(failure)
                    ? failure
                    : new ContainmentException(failure.Code, "No contained process is started without a desktop of the containers' own: " + failure.Message, failure);
            }
        }
    }

    /// <summary>Whether the station and desktop are still open (they are for the life of the process).</summary>
    public bool IsOpen => !_station.IsClosed && !_desktop.IsClosed;

    /// <summary>The desktop's access list as Windows holds it, and whether it is protected from inheritance.</summary>
    internal (RawAcl List, bool Protected) DesktopAccess() => AccessOf(_desktop, "the containers' desktop");

    /// <summary>The station's access list as Windows holds it: Windows' own or another program's when the station was there before.</summary>
    internal (RawAcl List, bool Protected) StationAccess() => AccessOf(_station, "the containers' window station");

    private static (RawAcl List, bool Protected) AccessOf(SafeHandle handle, string what)
    {
        PSECURITY_DESCRIPTOR descriptor;
        ACL* dacl;
        WIN32_ERROR read = PInvoke.GetSecurityInfo(new HANDLE(handle.DangerousGetHandle()), SE_OBJECT_TYPE.SE_WINDOW_OBJECT, OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION, null, null, &dacl, null, &descriptor);
        if (read != WIN32_ERROR.NO_ERROR)
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, $"GetSecurityInfo({what})", (int)read);
        }

        try
        {
            byte[] bytes = new byte[dacl->AclSize];
            new ReadOnlySpan<byte>(dacl, bytes.Length).CopyTo(bytes);
            PInvoke.GetSecurityDescriptorControl(descriptor, out ushort control, out _);
            return (new RawAcl(bytes, 0), (control & (ushort)SECURITY_DESCRIPTOR_CONTROL.SE_DACL_PROTECTED) != 0);
        }
        finally
        {
            PInvoke.LocalFree((HLOCAL)descriptor.Value);
        }
    }

    private static ContainerDesktop Create()
    {
        string capability = CapabilitySids.Derive(CapabilityNames.Toolchain);
        string logon = LogonSid();
        string station = string.Create(CultureInfo.InvariantCulture, $"D:P(A;;0x{StationAllAccess:X};;;SY)(A;;0x{StationAllAccess:X};;;{logon})(A;;0x{StationRights:X};;;{capability})");
        string desktop = string.Create(CultureInfo.InvariantCulture, $"D:P(A;;0x{DesktopAllAccess:X};;;SY)(A;;0x{DesktopAllAccess:X};;;{logon})(A;;0x{DesktopRights:X};;;{capability})");
        // The error is read inside the callback: freeing the descriptor afterwards overwrites the thread's last error.
        int stationError = 0;
        CloseWindowStationSafeHandle created = WithDescriptor(station, attributes =>
        {
            CloseWindowStationSafeHandle made = PInvoke.CreateWindowStation(null, 0, StationAllAccess, attributes);
            stationError = Marshal.GetLastPInvokeError();
            return made;
        });
        if (created.IsInvalid)
        {
            ContainmentException failure = SystemResources.Failure(ErrorCodes.ContainmentSetupFailed, "CreateWindowStationW", stationError);
            created.Dispose();
            throw failure;
        }

        // A desktop is created on the calling process's window station, so the Host moves onto the new one for the call and back.
        string desktopName = string.Create(CultureInfo.InvariantCulture, $"ag1s-{Environment.ProcessId}");
        HWINSTA previous = PInvoke.GetProcessWindowStation();
        if (!PInvoke.SetProcessWindowStation(new HWINSTA(created.DangerousGetHandle())))
        {
            ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentSetupFailed, "SetProcessWindowStation");
            created.Dispose();
            throw failure;
        }

        CloseDesktopSafeHandle desk;
        int error = 0;
        try
        {
            desk = WithDescriptor(desktop, attributes =>
            {
                fixed (char* name = desktopName)
                {
                    HDESK made = PInvoke.CreateDesktopEx(new PCWSTR(name), default, null, (DESKTOP_CONTROL_FLAGS)0u, DesktopAllAccess, &attributes, HeapKilobytes, null);
                    error = Marshal.GetLastPInvokeError();
                    return new CloseDesktopSafeHandle((nint)made.Value, ownsHandle: true);
                }
            });
        }
        finally
        {
            PInvoke.SetProcessWindowStation(previous);
        }

        if (desk.IsInvalid)
        {
            desk.Dispose();
            created.Dispose();
            throw SystemResources.Failure(ErrorCodes.ContainmentSetupFailed, "CreateDesktopExW", error);
        }

        return new ContainerDesktop(created, desk, NameOf(created) + "\\" + desktopName);
    }

    private static T WithDescriptor<T>(string sddl, Func<SECURITY_ATTRIBUTES, T> create)
    {
        if (!PInvoke.ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, PInvoke.SDDL_REVISION_1, out PSECURITY_DESCRIPTOR descriptor, out _))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "ConvertStringSecurityDescriptorToSecurityDescriptorW");
        }

        try
        {
            var attributes = new SECURITY_ATTRIBUTES { nLength = (uint)sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = descriptor.Value, bInheritHandle = false };
            return create(attributes);
        }
        finally
        {
            PInvoke.LocalFree((HLOCAL)descriptor.Value);
        }
    }

    private static string NameOf(SafeHandle station)
    {
        char* buffer = stackalloc char[256];
        uint needed;
        return PInvoke.GetUserObjectInformation(new HANDLE(station.DangerousGetHandle()), USER_OBJECT_INFORMATION_INDEX.UOI_NAME, buffer, 256 * sizeof(char), &needed)
            ? new string(buffer)
            : throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "GetUserObjectInformationW");
    }

    /// <summary>The logon SID of the Host's own token: the one session's processes, not every process of the user.</summary>
    private static string LogonSid()
    {
        using SafeFileHandle self = PInvoke.GetCurrentProcess_SafeHandle();
        if (!PInvoke.OpenProcessToken(self, TOKEN_ACCESS_MASK.TOKEN_QUERY, out SafeFileHandle token))
        {
            ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentSetupFailed, "OpenProcessToken");
            token.Dispose();
            throw failure;
        }

        using (token)
        {
            PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenLogonSid, null, 0, out uint needed);
            byte[] buffer = new byte[Math.Max(needed, 1)];
            fixed (byte* start = buffer)
            {
                if (needed == 0 || !PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenLogonSid, start, needed, out _))
                {
                    throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "GetTokenInformation(TokenLogonSid)");
                }

                var groups = (TOKEN_GROUPS*)start;
                return groups->GroupCount > 0
                    ? SafeSid.ToText(groups->Groups.AsSpan(1)[0].Sid)
                    : throw new ContainmentException(ErrorCodes.ContainmentSetupFailed, "The Host's token has no logon SID.");
            }
        }
    }
}
