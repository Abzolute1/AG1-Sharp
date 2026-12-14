using System.Runtime.InteropServices;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace Ag1.Security.Windows.Native;

/// <summary>A SID in native memory, made from its string form and freed when the handle is released.</summary>
internal sealed class SafeSid : SafeHandleZeroOrMinusOneIsInvalid
{
    /// <summary>Creates an empty handle; <see cref="Parse"/> is the way to obtain a SID.</summary>
    public SafeSid()
        : base(ownsHandle: true)
    {
    }

    /// <summary>The native SID. Valid only while this handle is alive.</summary>
    public PSID Sid => new(handle);

    /// <summary>Converts a SID in string form, for example <c>S-1-15-3-1</c>.</summary>
    public static unsafe SafeSid Parse(string text)
    {
        if (!PInvoke.ConvertStringSidToSid(text, out PSID sid))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "ConvertStringSidToSid");
        }

        var owner = new SafeSid();
        owner.SetHandle((nint)sid.Value);
        return owner;
    }

    /// <summary>The string form of a native SID.</summary>
    public static unsafe string ToText(PSID sid)
    {
        if (!PInvoke.ConvertSidToStringSid(sid, out PWSTR text))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "ConvertSidToStringSid");
        }

        try
        {
            return new string(text.Value);
        }
        finally
        {
            // The system allocated the text on the local heap.
            Marshal.FreeHGlobal((nint)text.Value);
        }
    }

    protected override bool ReleaseHandle()
    {
        Marshal.FreeHGlobal(handle);
        return true;
    }
}
