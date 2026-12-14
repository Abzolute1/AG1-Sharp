using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The model port names the profile (design spec P5.4 contract 1; plan revision 61, C1): every request of a session is sent
/// with the session's own profile, <c>KernelOptions.Provider</c>, and the local profile of contract 7 when none is given.
/// </summary>
public sealed class ProviderProfileTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_request_is_sent_with_the_sessions_profile_and_the_local_default_without_one()
    {
        var profile = new ProviderProfile("hosted", ProviderProtocol.OpenAiCompat, new Uri("https://models.example.com"), "m-1", 100_000, 8_000, SecretRef: "hosted.key");
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new Recording(FakeModelProvider.Answering(ModelScript.Say("One."), ModelScript.Say("Two.")));
        bench.ModelOverride = model;
        Assert.Same(ProviderProfile.LocalDefault, bench.Options.Provider);

        SessionActor first = await bench.StartSessionAsync();
        await first.PromptAsync("hello", Ct);
        bench.Options = bench.Options with { Provider = profile };
        SessionActor second = await bench.StartSessionAsync();
        await second.PromptAsync("hello", Ct);

        Assert.Equal([ProviderProfile.LocalDefault, profile], model.Profiles);
    }

    /// <summary>A model that keeps the profile of each request and answers as the inner one does.</summary>
    private sealed class Recording(IModelProvider<ModelRequest, ModelEvent> inner) : IModelProvider<ModelRequest, ModelEvent>
    {
        public List<ProviderProfile> Profiles { get; } = [];

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Profiles.Add(profile);
            await foreach (ModelEvent streamed in inner.StreamAsync(request, profile, cancellationToken))
            {
                yield return streamed;
            }
        }
    }
}
