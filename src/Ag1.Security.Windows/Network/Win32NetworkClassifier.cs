using Ag1.Security.Windows.Native;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Networking.NetworkListManager;
using Windows.Win32.Security;
using Windows.Win32.System.Com;
using Windows.Win32.System.Memory;

namespace Ag1.Security.Windows.Network;

/// <summary>
/// Reads the category of every connected network from the Windows Network List Manager, and the containers
/// exempt from loopback isolation from the firewall's API. Neither needs a privilege. Any failure on the way
/// gives <see cref="NetworkClasses.Unknown"/>, which is recorded as it is, or no list of exemptions, which
/// refuses a contained launch.
/// </summary>
/// <remarks>
/// The classifier asks one question: which networks are connected, and what is the category of each. That
/// is four calls on three objects, and they are made here through the objects' method tables. Bindings
/// generated for the whole of the three interfaces would bring about two thousand lines of automation
/// plumbing into the assembly that nothing ever runs (blocker B-P2-03).
/// </remarks>
internal sealed unsafe class Win32NetworkClassifier : INetworkClassifier
{
    // Each of the three interfaces is a dual interface: the three methods of IUnknown, the four of IDispatch,
    // then its own in the order netlistmgr.h declares them. Slots are counted from QueryInterface at 0.
    private const int ReleaseSlot = 2;

    /// <summary><c>INetworkListManager::GetNetworks</c>, the first method of its own.</summary>
    private const int GetNetworksSlot = 7;

    /// <summary><c>IEnumNetworks::Next</c>, after <c>get__NewEnum</c>.</summary>
    private const int NextSlot = 8;

    /// <summary><c>INetwork::GetCategory</c>, the twelfth method of its own.</summary>
    private const int GetCategorySlot = 18;

    private static readonly Guid ManagerClass = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
    private static readonly Guid ManagerInterface = new("DCB00000-570F-4A9B-8D69-199FDBA5723B");

    /// <inheritdoc />
    public NetworkClasses Classify()
    {
        // The calling thread may or may not have COM initialised; an apartment of another kind is used as it is.
        HRESULT initialised = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
        try
        {
            return Read();
        }
        finally
        {
            if (initialised.Succeeded)
            {
                PInvoke.CoUninitialize();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string>? LoopbackExemptContainers()
    {
        uint count = 0;
        SID_AND_ATTRIBUTES* sids = null;
        try
        {
            if (PInvoke.NetworkIsolationGetAppContainerConfig(out count, out sids) != 0)
            {
                return null;
            }

            string[] exempt = new string[count];
            for (uint index = 0; index < count; index++)
            {
                exempt[index] = SafeSid.ToText(sids[index].Sid);
            }

            return exempt;
        }
        finally
        {
            // The function's documentation: the array and each SID in it are the caller's to free, from the process heap.
            if (sids is not null)
            {
                HANDLE heap = PInvoke.GetProcessHeap();
                for (uint index = 0; index < count; index++)
                {
                    PInvoke.HeapFree(heap, HEAP_FLAGS.HEAP_NONE, sids[index].Sid.Value);
                }

                PInvoke.HeapFree(heap, HEAP_FLAGS.HEAP_NONE, sids);
            }
        }
    }

    private static NetworkClasses Read()
    {
        Guid manager = ManagerClass;
        Guid wanted = ManagerInterface;
        void** created = stackalloc void*[1];
        if (PInvoke.CoCreateInstance(&manager, null, CLSCTX.CLSCTX_ALL, &wanted, created).Failed || *created is null)
        {
            return NetworkClasses.Unknown;
        }

        void* list = *created;
        void** enumerator = stackalloc void*[1];
        try
        {
            var getNetworks = (delegate* unmanaged[Stdcall]<void*, NLM_ENUM_NETWORK, void**, HRESULT>)Method(list, GetNetworksSlot);
            if (getNetworks(list, NLM_ENUM_NETWORK.NLM_ENUM_NETWORK_CONNECTED, enumerator).Failed || *enumerator is null)
            {
                // The system would not say. Nothing is assumed.
                return NetworkClasses.Unknown;
            }

            try
            {
                return Count(*enumerator);
            }
            finally
            {
                Release(*enumerator);
            }
        }
        finally
        {
            Release(list);
        }
    }

    private static NetworkClasses Count(void* connected)
    {
        int open = 0;
        int home = 0;
        int domain = 0;

        // The enumerator and the network write through these; one network at a time.
        void** network = stackalloc void*[1];
        uint* fetched = stackalloc uint[1];
        NLM_NETWORK_CATEGORY* category = stackalloc NLM_NETWORK_CATEGORY[1];
        var next = (delegate* unmanaged[Stdcall]<void*, uint, void**, uint*, HRESULT>)Method(connected, NextSlot);
        while (true)
        {
            *network = null;
            *fetched = 0;
            if (next(connected, 1, network, fetched).Failed)
            {
                return NetworkClasses.Unknown;
            }

            if (*fetched == 0 || *network is null)
            {
                return new NetworkClasses(open, home, domain);
            }

            var getCategory = (delegate* unmanaged[Stdcall]<void*, NLM_NETWORK_CATEGORY*, HRESULT>)Method(*network, GetCategorySlot);
            HRESULT read = getCategory(*network, category);
            Release(*network);
            if (read.Failed)
            {
                return NetworkClasses.Unknown;
            }

            switch (*category)
            {
                case NLM_NETWORK_CATEGORY.NLM_NETWORK_CATEGORY_PRIVATE:
                    home++;
                    break;
                case NLM_NETWORK_CATEGORY.NLM_NETWORK_CATEGORY_DOMAIN_AUTHENTICATED:
                    domain++;
                    break;
                case NLM_NETWORK_CATEGORY.NLM_NETWORK_CATEGORY_PUBLIC:
                    open++;
                    break;
                default:
                    return NetworkClasses.Unknown;
            }
        }
    }

    /// <summary>The method at <paramref name="slot"/> of the method table <paramref name="instance"/> begins with.</summary>
    private static void* Method(void* instance, int slot) => (*(void***)instance)[slot];

    private static void Release(void* instance) => ((delegate* unmanaged[Stdcall]<void*, uint>)Method(instance, ReleaseSlot))(instance);
}
