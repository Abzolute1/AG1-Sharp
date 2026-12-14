using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>model.list</c> (plan revision 86, design notes C31): the profiles as they are stated and the one the
/// Host's sessions talk to, read by an <c>automation</c> connection, and never a key's reference.
/// </summary>
public sealed class ModelListTests
{
    /// <summary>The profiles this build ships (audit 2026-12-02, P1), in their order.</summary>
    private static readonly string[] BuiltIn = ["local", "anthropic", "claude-fable-5-2", "claude-sonnet-5-5", "claude-haiku-5-5"];

    [Fact]
    public async Task A_Host_without_a_model_lists_the_built_in_profiles_and_none_in_use()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        ModelListBody listed = await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody());

        Assert.Null(listed.InUse);
        Assert.Equal(BuiltIn, listed.Profiles.Select(static profile => profile.Id), StringComparer.Ordinal);
        Assert.Equal(
            new ModelProfileBody("local", ModelProtocols.OpenAiCompat, "local", 200_000, 32_768, Local: true, "http://127.0.0.1:8080", NeedsKey: false, 600_000, 60_000, BuiltIn: true),
            listed.Profiles[0]);
        Assert.Equal(
            new ModelProfileBody("anthropic", ModelProtocols.Anthropic, "claude-opus-5-5", 1_000_000, 128_000, Local: false, "https://api.anthropic.com", NeedsKey: true, 120_000, 60_000, BuiltIn: true),
            listed.Profiles[1]);
        AssertNoKeyReference(listed);
    }

    [Fact]
    public async Task A_Host_talking_to_a_built_in_profile_names_it_in_use()
    {
        await using HostBench bench = await HostBench.StartAsync(providers: Composed(ProviderProfile.AnthropicDefault));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        ModelListBody listed = await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody());

        Assert.Equal(("anthropic", "anthropic", true, "high"), (listed.InUse, listed.Default, listed.Fixed, listed.Effort));
        Assert.Equal(BuiltIn, listed.Profiles.Select(static profile => profile.Id), StringComparer.Ordinal);
        AssertNoKeyReference(listed);
    }

    [Fact]
    public async Task A_composed_profile_comes_first_with_its_effort_and_its_own_waits()
    {
        ProviderProfile bench = ProviderProfile.LocalDefault with
        {
            Id = "bench",
            BaseUrl = new Uri("http://127.0.0.1:9"),
            Model = "bench-model",
            Effort = "high",
            PrefillTimeoutMs = 5_000,
            IdleTimeoutMs = 2_000,
        };
        await using HostBench host = await HostBench.StartAsync(providers: Composed(bench));
        TestClient automation = await host.ConnectAsync(IpcProtocol.AutomationRole);

        ModelListBody listed = await automation.CallAsync<EmptyBody, ModelListBody>(UiMethods.ModelList, new EmptyBody());

        Assert.Equal("bench", listed.InUse);
        Assert.Equal(["bench", .. BuiltIn], listed.Profiles.Select(static profile => profile.Id), StringComparer.Ordinal);
        Assert.Equal(
            new ModelProfileBody("bench", ModelProtocols.OpenAiCompat, "bench-model", 200_000, 32_768, Local: true, "http://127.0.0.1:9", NeedsKey: false, 5_000, 2_000, Effort: "high"),
            listed.Profiles[0]);
    }

    private static ProviderComposition Composed(ProviderProfile profile) =>
        new(profile, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), []);

    /// <summary>Neither the body's shape nor its text carries a key's reference.</summary>
    private static void AssertNoKeyReference(ModelListBody listed)
    {
        string text = IpcBody.Encode(listed).GetRawText();
        Assert.DoesNotContain("secret", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(typeof(ModelProfileBody).GetProperties(), static property => property.Name.Contains("Secret", StringComparison.Ordinal));
    }
}
