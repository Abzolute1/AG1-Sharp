using System.Runtime.InteropServices;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Native;
using Windows.Win32;
using Windows.Win32.Security;

namespace Ag1.Security.Windows.Profiles;

/// <summary>
/// Capability SIDs (design spec §6.3). The operating system derives a SID from a capability name; the same
/// name always yields the same SID, so nothing is stored but the name.
/// </summary>
internal static class CapabilitySids
{
    /// <summary>
    /// The well-known <c>internetClient</c> capability. No tier is granted it (design spec §6.3, revision 7):
    /// on a network Windows classes as public it reaches the local network (blocker B-P2-02). It is named here
    /// so that its absence from a token can be asserted.
    /// </summary>
    public const string InternetClient = "S-1-15-3-1";

    /// <summary>The well-known <c>internetClientServer</c> capability, which lets a container accept connections from the internet.</summary>
    public const string InternetClientServer = "S-1-15-3-2";

    /// <summary>The well-known <c>privateNetworkClientServer</c> capability, which lets a container accept connections from the local network.</summary>
    public const string PrivateNetworkClientServer = "S-1-15-3-3";

    /// <summary>
    /// The three capabilities without which Windows lets a container neither open nor accept a connection on the
    /// network (design spec revision 32, row S-P2-05). No tier holds any of them.
    /// </summary>
    public static IReadOnlyList<string> Network { get; } = [InternetClient, InternetClientServer, PrivateNetworkClientServer];

    /// <summary>
    /// The capability SIDs an AppContainer tier's token must hold exactly, in ordinal order. The network tier
    /// holds what the write tier holds and nothing more: what it sends to the network, the Host sends for it. Each
    /// container holds its own session scratch capability (audit 2026-12-02, C2).
    /// </summary>
    public static IReadOnlyList<string> ForTier(ContainmentTier tier, WorkspaceId workspaceId, SessionId sessionId, ContainerRole role = ContainerRole.Tier)
    {
        var sids = new List<string>();
        foreach (string name in CapabilityNames.ForTier(tier, workspaceId, sessionId, role))
        {
            sids.Add(Derive(name));
        }

        sids.Sort(StringComparer.Ordinal);
        return sids;
    }

    /// <summary>Derives the SID of a named capability.</summary>
    public static unsafe string Derive(string capabilityName)
    {
        if (!PInvoke.DeriveCapabilitySidsFromName(capabilityName, out PSID* groupSids, out uint groupCount, out PSID* sids, out uint count))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "DeriveCapabilitySidsFromName");
        }

        try
        {
            return count == 1
                ? SafeSid.ToText(sids[0])
                : throw new ContainmentException(ErrorCodes.ContainmentSetupFailed, $"Capability '{capabilityName}' derived {count} SIDs; exactly one was expected.");
        }
        finally
        {
            Free(groupSids, groupCount);
            Free(sids, count);
        }
    }

    /// <summary>
    /// Each SID and the array itself were allocated by the operating system on the local heap, which is the heap
    /// <see cref="Marshal.FreeHGlobal"/> frees.
    /// </summary>
    private static unsafe void Free(PSID* sids, uint count)
    {
        if (sids is null)
        {
            return;
        }

        for (uint index = 0; index < count; index++)
        {
            Marshal.FreeHGlobal((nint)sids[index].Value);
        }

        Marshal.FreeHGlobal((nint)sids);
    }
}
