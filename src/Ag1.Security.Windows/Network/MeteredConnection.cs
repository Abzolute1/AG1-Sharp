using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;

namespace Ag1.Security.Windows.Network;

/// <summary>
/// Whether Windows says the PC's connection to the internet costs by the byte (2026-12-03, the coordinator's question): metered, by a
/// fixed or variable plan, roaming, or over its data limit, as the Network List Manager's cost manager tells it (the setting "metered
/// connection" of Settings, Network). The directory does not read 74 MB of the MCP registry on its own then. One call on one object,
/// made through its method table, as <see cref="Win32NetworkClassifier"/> calls the network list; any failure answers "not metered",
/// as Windows itself does when it cannot tell.
/// </summary>
public static unsafe class MeteredConnection
{
    // INetworkCostManager is an IUnknown interface: QueryInterface, AddRef, Release, then GetCost.
    private const int ReleaseSlot = 2;
    private const int GetCostSlot = 3;

    // NLM_CONNECTION_COST in netlistmgr.h.
    private const uint Fixed = 0x2;
    private const uint Variable = 0x4;
    private const uint OverDataLimit = 0x10000;
    private const uint Roaming = 0x40000;

    private static readonly Guid ManagerClass = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
    private static readonly Guid CostManagerInterface = new("DCB00008-570F-4A9B-8D69-199FDBA5723B");

    /// <summary>Whether the connection Windows uses now is metered; false when it cannot tell.</summary>
    public static bool IsMetered()
    {
        HRESULT initialised = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
        try
        {
            return Billable(Cost());
        }
        finally
        {
            if (initialised.Succeeded)
            {
                PInvoke.CoUninitialize();
            }
        }
    }

    internal static bool Billable(uint? cost) =>
        cost is { } flags && (flags & (Fixed | Variable | OverDataLimit | Roaming)) != 0;

    private static uint? Cost()
    {
        Guid manager = ManagerClass;
        Guid wanted = CostManagerInterface;
        void** created = stackalloc void*[1];
        if (PInvoke.CoCreateInstance(&manager, null, CLSCTX.CLSCTX_ALL, &wanted, created).Failed || *created is null)
        {
            return null;
        }

        void* costs = *created;
        try
        {
            uint* cost = stackalloc uint[1];
            var getCost = (delegate* unmanaged[Stdcall]<void*, uint*, void*, HRESULT>)Method(costs, GetCostSlot);

            // No destination: the cost of the machine's connection to the internet.
            return getCost(costs, cost, null).Failed ? null : *cost;
        }
        finally
        {
            ((delegate* unmanaged[Stdcall]<void*, uint>)Method(costs, ReleaseSlot))(costs);
        }
    }

    private static void* Method(void* instance, int slot) => (*(void***)instance)[slot];
}
