using System.Runtime.InteropServices;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace Ag1.Security.Windows.Launching;

/// <summary>Reads, from a process that has not run yet, the facts the launcher must verify (design spec §7.8 step 6).</summary>
internal static unsafe class TokenReader
{
    private const int InsufficientBuffer = 122;

    public static TokenFacts Read(SafeFileHandle process, SafeFileHandle job)
    {
        if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, out SafeFileHandle token))
        {
            ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentVerificationFailed, "OpenProcessToken");
            token.Dispose();
            throw failure;
        }

        using (token)
        {
            bool isAppContainer = Fixed<uint>(token, TOKEN_INFORMATION_CLASS.TokenIsAppContainer) != 0;
            bool elevated = Fixed<TOKEN_ELEVATION>(token, TOKEN_INFORMATION_CLASS.TokenElevation).TokenIsElevated != 0;
            if (!PInvoke.IsProcessInJob(process, job, out BOOL inJob))
            {
                throw Win32.Failure(ErrorCodes.ContainmentVerificationFailed, "IsProcessInJob");
            }

            return new TokenFacts(isAppContainer, isAppContainer ? ContainerSid(token) : null, Capabilities(token), inJob, elevated);
        }
    }

    private static string ContainerSid(SafeFileHandle token)
    {
        byte[] buffer = Variable(token, TOKEN_INFORMATION_CLASS.TokenAppContainerSid);
        fixed (byte* start = buffer)
        {
            return SafeSid.ToText(((TOKEN_APPCONTAINER_INFORMATION*)start)->TokenAppContainer);
        }
    }

    private static string[] Capabilities(SafeFileHandle token)
    {
        byte[] buffer = Variable(token, TOKEN_INFORMATION_CLASS.TokenCapabilities);
        fixed (byte* start = buffer)
        {
            var groups = (TOKEN_GROUPS*)start;
            string[] sids = new string[groups->GroupCount];
            Span<SID_AND_ATTRIBUTES> entries = groups->Groups.AsSpan(sids.Length);
            for (int index = 0; index < sids.Length; index++)
            {
                sids[index] = SafeSid.ToText(entries[index].Sid);
            }

            Array.Sort(sids, StringComparer.Ordinal);
            return sids;
        }
    }

    private static T Fixed<T>(SafeFileHandle token, TOKEN_INFORMATION_CLASS informationClass)
        where T : unmanaged
    {
        T value = default;
        if (!PInvoke.GetTokenInformation(token, informationClass, &value, (uint)sizeof(T), out _))
        {
            throw Win32.Failure(ErrorCodes.ContainmentVerificationFailed, $"GetTokenInformation({informationClass})");
        }

        return value;
    }

    private static byte[] Variable(SafeFileHandle token, TOKEN_INFORMATION_CLASS informationClass)
    {
        if (PInvoke.GetTokenInformation(token, informationClass, null, 0, out uint needed) || Marshal.GetLastPInvokeError() != InsufficientBuffer)
        {
            throw Win32.Failure(ErrorCodes.ContainmentVerificationFailed, $"GetTokenInformation({informationClass})");
        }

        byte[] buffer = new byte[needed];
        fixed (byte* start = buffer)
        {
            if (!PInvoke.GetTokenInformation(token, informationClass, start, needed, out _))
            {
                throw Win32.Failure(ErrorCodes.ContainmentVerificationFailed, $"GetTokenInformation({informationClass})");
            }
        }

        return buffer;
    }
}
