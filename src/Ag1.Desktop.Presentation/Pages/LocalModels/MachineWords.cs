using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>The machine line of Local models ("NVIDIA GeForce RTX 4090, 24 GB video memory · 64 GB memory · 16 processor cores"), from the Host's own report.</summary>
internal static class MachineWords
{
    /// <summary>
    /// The words of a machine as the Host reports it (<c>localmodel.list</c>), as the board writes them; a figure the Host does not
    /// know (zero) is left out rather than guessed, and a machine the Host knows nothing of gives no words at all.
    /// </summary>
    public static IReadOnlyList<string> Of(MachineBody machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (machine.Gpus.Count == 0 && machine.RamBytes <= 0 && machine.PhysicalCores <= 0)
        {
            return [];
        }

        var parts = new List<string>();
        GpuBody? used = machine.Gpus.FirstOrDefault(gpu => string.Equals(gpu.Name, machine.GpuUsed, StringComparison.Ordinal));
        if ((used ?? (machine.Gpus.Count > 0 ? machine.Gpus[0] : null)) is { } gpu)
        {
            parts.Add(gpu.DedicatedBytes > 0 ? gpu.Name + ", " + Gigabytes(gpu.DedicatedBytes) + " video memory" : gpu.Name);
        }
        else
        {
            parts.Add("No graphics card a model can use");
        }

        if (machine.RamBytes > 0)
        {
            parts.Add(Gigabytes(machine.RamBytes) + " memory");
        }

        if (machine.PhysicalCores > 0)
        {
            parts.Add(machine.PhysicalCores.ToString(CultureInfo.InvariantCulture) + " processor cores");
        }

        return parts;
    }

    /// <summary>Memory as Windows labels it: binary gigabytes, whole.</summary>
    private static string Gigabytes(long bytes) => Math.Round(bytes / 1_073_741_824.0).ToString(CultureInfo.InvariantCulture) + " GB";
}
