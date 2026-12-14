using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// Which llama.cpp build suits this PC, and why in one line. An NVIDIA card gets CUDA: CUDA 13 from driver 620 (NVIDIA's R620 branch,
/// which CUDA 13.5 needs), CUDA 12.4 from driver 551.61, each with its CUDA runtime; an older NVIDIA driver, an AMD or an Intel card get
/// Vulkan, which their drivers carry; a PC without a graphics card worth using gets the build for the processor. Only x64 builds are
/// chosen; an Arm PC gets the processor build for Arm when the release has one.
/// </summary>
internal static class LlamaChoice
{
    private const double Cuda13Driver = 620.0;
    private const double Cuda12Driver = 551.61;

    /// <summary>The files of <paramref name="release"/> for a PC with <paramref name="machine"/>, the build's name, and why.</summary>
    /// <exception cref="Ag1Exception">The release has no build for this PC.</exception>
    public static (IReadOnlyList<LlamaAsset> Assets, string Flavour, string Reason) Choose(LlamaRelease release, MachineFacts machine, bool arm = false)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(machine);
        if (arm)
        {
            return Pick(release, "cpu-arm64", null, "CPU", "This PC has an Arm processor; llama.cpp's build for it runs on the processor.");
        }

        GpuFacts? gpu = machine.Gpus.Where(static one => one.DedicatedBytes >= Fit.FitBudget.MinimumGpu).MaxBy(static one => one.DedicatedBytes);
        if (gpu is null)
        {
            return Pick(release, "cpu-x64", null, "CPU", "No graphics card with enough memory was found, so the build that runs on the processor.");
        }

        if (gpu.VendorId != GpuFacts.Nvidia)
        {
            return Pick(release, "vulkan-x64", null, "Vulkan", $"Vulkan runs on your {gpu.Name} with the driver it has.");
        }

        double? driver = double.TryParse(gpu.NvidiaDriver, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double version) ? version : null;
        string named = driver is null ? $"your {gpu.Name}" : $"your {gpu.Name} (driver {gpu.NvidiaDriver})";
        if (driver >= Cuda13Driver && Cuda(release, "13") is { } cuda13)
        {
            return Pick(release, $"cuda-{cuda13}-x64", $"cudart-llama-bin-win-cuda-{cuda13}-x64.zip", "CUDA 13", $"CUDA {cuda13} for {named}: the fastest build for it.");
        }

        if ((driver is null || driver >= Cuda12Driver) && Cuda(release, "12") is { } cuda12)
        {
            return Pick(release, $"cuda-{cuda12}-x64", $"cudart-llama-bin-win-cuda-{cuda12}-x64.zip", "CUDA 12", $"CUDA {cuda12} for {named}: the fastest build its driver runs.");
        }

        return Pick(release, "vulkan-x64", null, "Vulkan", $"Vulkan for {named}: its driver is older than CUDA 12.4 needs ({Cuda12Driver.ToString(CultureInfo.InvariantCulture)}). Updating the driver allows the faster CUDA build.");
    }

    /// <summary>The CUDA version of the release's CUDA build of major version <paramref name="major"/>, such as <c>12.4</c>; null when it has none.</summary>
    private static string? Cuda(LlamaRelease release, string major) =>
        release.Assets
            .Select(static asset => asset.Name)
            .Where(name => name.StartsWith("llama-", StringComparison.Ordinal) && name.Contains("-bin-win-cuda-" + major + ".", StringComparison.Ordinal) && name.EndsWith("-x64.zip", StringComparison.Ordinal))
            .Select(static name => name[(name.IndexOf("-cuda-", StringComparison.Ordinal) + 6)..name.LastIndexOf("-x64.zip", StringComparison.Ordinal)])
            .OrderDescending(StringComparer.Ordinal)
            .FirstOrDefault();

    private static (IReadOnlyList<LlamaAsset> Assets, string Flavour, string Reason) Pick(LlamaRelease release, string build, string? runtime, string flavour, string reason)
    {
        LlamaAsset main = release.Assets.FirstOrDefault(asset => string.Equals(asset.Name, $"llama-{release.Tag}-bin-win-{build}.zip", StringComparison.Ordinal))
            ?? throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"llama.cpp {release.Tag} has no {flavour} build for Windows ({build}).");
        if (runtime is null)
        {
            return ([main], flavour, reason);
        }

        LlamaAsset cudart = release.Assets.FirstOrDefault(asset => string.Equals(asset.Name, runtime, StringComparison.Ordinal))
            ?? throw new Ag1Exception(ErrorCodes.LocalDownloadRefused, $"llama.cpp {release.Tag} has no CUDA runtime ({runtime}) beside its {flavour} build.");
        return ([main, cudart], flavour, reason);
    }
}
