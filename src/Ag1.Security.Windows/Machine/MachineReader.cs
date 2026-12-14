using System.Globalization;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.System.SystemInformation;

namespace Ag1.Security.Windows.Machine;

/// <summary>
/// Reads what this PC has for running a model, with no privilege and no package: memory from <c>GlobalMemoryStatusEx</c>, cores from
/// <c>GetLogicalProcessorInformationEx</c>, the processor's name from the registry, and each graphics adapter's name, memory and driver
/// from DXGI through the adapters' method tables (as <see cref="Network.Win32NetworkClassifier"/> calls the network list), which needs
/// neither Direct3D nor a window. Software adapters are left out. A part that cannot be read is reported as none, never guessed.
/// </summary>
public static unsafe class MachineReader
{
    // IDXGIFactory1: IUnknown's three, IDXGIObject's four, IDXGIFactory's five (EnumAdapters at 7 ... CreateSoftwareAdapter at 11), then EnumAdapters1.
    private const int ReleaseSlot = 2;
    private const int EnumAdapters1Slot = 12;

    // IDXGIAdapter1: IUnknown's three, IDXGIObject's four, IDXGIAdapter's EnumOutputs (7), GetDesc (8), CheckInterfaceSupport (9), then GetDesc1.
    private const int CheckInterfaceSupportSlot = 9;
    private const int GetDesc1Slot = 10;

    private const int NotFound = unchecked((int)0x887A0002); // DXGI_ERROR_NOT_FOUND: no adapter at that index.
    private const uint MicrosoftBasicRender = 0x1414;

    private static readonly Guid Factory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid Device = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");

    /// <summary>What this PC has now.</summary>
    public static MachineFacts Read()
    {
        (long total, long available) = Memory();
        (int physical, int logical) = Cores();
        return new MachineFacts(total, available, CpuName(), physical, logical, Adapters());
    }

    private static (long Total, long Available) Memory()
    {
        MEMORYSTATUSEX status = default;
        status.dwLength = (uint)sizeof(MEMORYSTATUSEX);
        return PInvoke.GlobalMemoryStatusEx(&status) ? ((long)status.ullTotalPhys, (long)status.ullAvailPhys) : (0, 0);
    }

    /// <summary>The physical cores (one record per core of <c>RelationProcessorCore</c>) and the logical processors.</summary>
    private static (int Physical, int Logical) Cores()
    {
        int logical = Environment.ProcessorCount;
        uint length = 0;
        _ = PInvoke.GetLogicalProcessorInformationEx(LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore, null, &length);
        if (length is 0 or > 1 << 20)
        {
            return (logical, logical);
        }

        byte[] buffer = new byte[length];
        fixed (byte* start = buffer)
        {
            if (!PInvoke.GetLogicalProcessorInformationEx(LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore, (SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX*)start, &length))
            {
                return (logical, logical);
            }

            // Each record begins with its relationship (4 bytes) and its own size (4 bytes).
            int cores = 0;
            for (uint offset = 0; offset + 8 <= length;)
            {
                uint size = *(uint*)(start + offset + 4);
                if (size == 0)
                {
                    break;
                }

                cores += *(int*)(start + offset) == (int)LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore ? 1 : 0;
                offset += size;
            }

            return (cores > 0 ? cores : logical, logical);
        }
    }

    private static string? CpuName()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return key?.GetValue("ProcessorNameString") is string name && name.Trim() is { Length: > 0 } trimmed ? trimmed : null;
    }

    private static List<GpuFacts> Adapters()
    {
        var found = new List<GpuFacts>();
        Guid wanted = Factory1;
        void** created = stackalloc void*[1];
        if (PInvoke.CreateDXGIFactory1(&wanted, created).Failed || *created is null)
        {
            return found;
        }

        void* factory = *created;

        try
        {
            var enumerate = (delegate* unmanaged[Stdcall]<void*, uint, void**, HRESULT>)Method(factory, EnumAdapters1Slot);
            void** enumerated = stackalloc void*[1];
            for (uint index = 0; index < 16; index++)
            {
                *enumerated = null;
                HRESULT result = enumerate(factory, index, enumerated);
                if (result.Value == NotFound || result.Failed || *enumerated is null)
                {
                    break;
                }

                void* adapter = *enumerated;

                try
                {
                    if (Describe(adapter) is { } gpu)
                    {
                        found.Add(gpu);
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        finally
        {
            Release(factory);
        }

        return [.. found.OrderByDescending(static gpu => gpu.DedicatedBytes)];
    }

    private static GpuFacts? Describe(void* adapter)
    {
        DXGI_ADAPTER_DESC1 description = default;
        var getDesc1 = (delegate* unmanaged[Stdcall]<void*, DXGI_ADAPTER_DESC1*, HRESULT>)Method(adapter, GetDesc1Slot);
        if (getDesc1(adapter, &description).Failed || description.Flags.HasFlag(DXGI_ADAPTER_FLAG.DXGI_ADAPTER_FLAG_SOFTWARE) || description.VendorId == MicrosoftBasicRender)
        {
            return null;
        }

        string name = description.Description.ToString().TrimEnd('\0').Trim();
        return new GpuFacts(name.Length == 0 ? "Graphics adapter" : name, description.VendorId, (long)description.DedicatedVideoMemory, (long)description.SharedSystemMemory, Driver(adapter));
    }

    /// <summary>The user-mode driver's version, which <c>CheckInterfaceSupport</c> gives for <c>IDXGIDevice</c> as four 16-bit parts.</summary>
    private static string? Driver(void* adapter)
    {
        Guid device = Device;
        long* read = stackalloc long[1];
        var check = (delegate* unmanaged[Stdcall]<void*, Guid*, long*, HRESULT>)Method(adapter, CheckInterfaceSupportSlot);
        if (check(adapter, &device, read).Failed || *read == 0)
        {
            return null;
        }

        long version = *read;

        return string.Create(CultureInfo.InvariantCulture, $"{(version >> 48) & 0xFFFF}.{(version >> 32) & 0xFFFF}.{(version >> 16) & 0xFFFF}.{version & 0xFFFF}");
    }

    /// <summary>The method at <paramref name="slot"/> of the method table <paramref name="instance"/> begins with.</summary>
    private static void* Method(void* instance, int slot) => (*(void***)instance)[slot];

    private static void Release(void* instance) => ((delegate* unmanaged[Stdcall]<void*, uint>)Method(instance, ReleaseSlot))(instance);
}
