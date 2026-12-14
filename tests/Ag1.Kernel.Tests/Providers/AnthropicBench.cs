using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Tests.Support;
using Ag1.Providers.Anthropic;
using Ag1.Testing;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Kernel.Tests.Providers;

/// <summary>
/// The Anthropic adapter in front of the Kernel, offline: each request is answered by the next of the fixture streams
/// given, through an egress in memory (plan revision 62, design notes C7).
/// </summary>
internal static class AnthropicBench
{
    /// <summary>A bench whose sessions talk to the Anthropic adapter, which answers with the fixtures named, in order.</summary>
    public static async Task<(KernelBench Bench, ScriptedEgress Egress)> CreateAsync(params string[] fixtures)
    {
        var answers = new Queue<string>(fixtures);
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream(Stream(answers.Dequeue())))));
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = new AnthropicProvider(egress, new FakeTimeProvider());
        bench.Options = bench.Options with { Provider = ProviderProfile.AnthropicDefault };
        return (bench, egress);
    }

    /// <summary>The bytes of the Anthropic fixture <paramref name="name"/>.</summary>
    public static byte[] Stream(string name) => File.ReadAllBytes(RepositoryPaths.Fixture("providers", "anthropic", name + ".sse"));

    /// <summary>The events the adapter gives for the fixture <paramref name="name"/>.</summary>
    public static async Task<List<ModelEvent>> EventsAsync(string name, CancellationToken cancellationToken)
    {
        var provider = new AnthropicProvider(ScriptedEgress.Serving(Stream(name)), new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(new ModelRequest("s", [new UserMessage("tail")], [], 100, ModelEffort.None), ProviderProfile.AnthropicDefault, cancellationToken))
        {
            events.Add(one);
        }

        return events;
    }
}
