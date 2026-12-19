using Ag1.Domain.Policy;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

internal static class KnownStateSetup
{
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string Hex(string content) => ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(content));

    internal static async Task<KernelBench> BenchAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Edits();
        await bench.SetModeAsync(SessionMode.Standard);
        return bench;
    }
}
