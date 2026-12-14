using Ag1.Host.Egress;
using Ag1.Host.LocalModels;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.Tests.LocalModels.Support;

/// <summary>A real Host whose local models see a fixed PC and, for downloads, a stand-in release server instead of the network.</summary>
internal static class LocalBench
{
    private const long GiB = 1L << 30;

    /// <summary>The owner's PC: an RTX 4080 with 16 GB, 64 GB of memory, 12 cores.</summary>
    public static readonly MachineFacts OwnersPc = new(64 * GiB, 40 * GiB, "AMD Ryzen 9 5900X 12-Core Processor", 12, 24, [new GpuFacts("NVIDIA GeForce RTX 4080", GpuFacts.Nvidia, 16 * GiB, 32 * GiB, "32.0.16.1692")]);

    /// <summary>A Host whose local models are composed with <paramref name="local"/>.</summary>
    public static Task<HostBench> StartAsync(LocalComposition local) =>
        HostBench.StartAsync(providers: new ProviderComposition(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [], Local: local));
}
