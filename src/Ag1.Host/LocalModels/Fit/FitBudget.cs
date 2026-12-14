using Ag1.Security.Windows.Machine;

namespace Ag1.Host.LocalModels.Fit;

/// <summary>
/// What this PC can give a model, from what it has. Some of each memory is held back for everything else:
/// <list type="bullet">
/// <item><description>graphics memory: 5 % of it and 600 MiB more, for the driver's own context and the Windows desktop
/// (<c>usable = dedicated × 0.95 − 600 MiB</c>);</description></item>
/// <item><description>system memory: 20 % of it, and at least 4 GiB, for Windows and the programs that run beside the model
/// (<c>usable = ram − max(4 GiB, ram × 0.2)</c>).</description></item>
/// </list>
/// Only the adapter with the most dedicated memory is used, and only when it has at least <see cref="MinimumGpu"/>: an integrated
/// adapter that borrows system memory is not faster than the processor for this.
/// </summary>
/// <param name="GpuName">The graphics adapter used; null when there is none worth using.</param>
/// <param name="GpuTotal">Its dedicated memory.</param>
/// <param name="GpuUsable">What of it a model may take.</param>
/// <param name="RamTotal">The installed memory.</param>
/// <param name="RamUsable">What of it a model may take.</param>
/// <param name="PhysicalCores">The processor's cores.</param>
internal sealed record FitBudget(string? GpuName, long GpuTotal, long GpuUsable, long RamTotal, long RamUsable, int PhysicalCores)
{
    /// <summary>The least dedicated memory a graphics adapter must have to be used.</summary>
    public const long MinimumGpu = 2L << 30;

    private const long GpuHeldBack = 600L << 20;
    private const long RamHeldBackAtLeast = 4L << 30;

    /// <summary>Whether a graphics adapter is used at all.</summary>
    public bool HasGpu => GpuName is not null;

    /// <summary>The budget of a PC that has <paramref name="machine"/>.</summary>
    public static FitBudget Of(MachineFacts machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        GpuFacts? gpu = machine.Gpus.Where(static one => one.DedicatedBytes >= MinimumGpu).MaxBy(static one => one.DedicatedBytes);
        long gpuUsable = gpu is null ? 0 : Math.Max(0, (long)(gpu.DedicatedBytes * 0.95) - GpuHeldBack);
        long ramUsable = Math.Max(0, machine.RamBytes - Math.Max(RamHeldBackAtLeast, (long)(machine.RamBytes * 0.2)));
        return new FitBudget(gpu?.Name, gpu?.DedicatedBytes ?? 0, gpuUsable, machine.RamBytes, ramUsable, Math.Max(1, machine.PhysicalCores));
    }
}
