using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Testing.Manifest;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// A session's level is one of its model's (provider setup of 2026-12-03): a level the model lacks is refused; a switch keeps the
/// session's level when the new model has it and otherwise falls back, high where the model has it (P11) else its default; the levels
/// travel with the profile to the wire; and the default rule, with two providers connected, takes the first connected provider's
/// preferred model in the catalog's order, as its file names it.
/// </summary>
public sealed class EffortChoiceTests : IAsyncDisposable
{
    private static readonly SessionId Session = new(0x5e55);
    private readonly string _folder = TestManifest.CreateFolder("ag1s-effort-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        TestManifest.DeleteFolder(_folder);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_level_the_model_lacks_is_refused_and_a_switch_keeps_or_falls_back()
    {
        await using ProviderDirectory directory = await DirectoryAsync("deepseek", "anthropic");
        var catalog = new ModelCatalog(new ModelStore(_folder), directory: directory);

        catalog.Choose(Session, "deepseek-v4-pro", "max");
        (ProviderProfile? deepseek, ModelEffort onDeepSeek) = catalog.For(Session);
        Ag1Exception notALevel = Assert.Throws<MalformedValueException>(() => catalog.Choose(Session, "deepseek-v4-pro", "medium"));
        catalog.Choose(Session, "anthropic", null);
        (ProviderProfile? opus, ModelEffort kept) = catalog.For(Session);
        catalog.Choose(Session, "anthropic", "medium");
        catalog.Choose(Session, "deepseek-flash", null);
        (_, ModelEffort fellBack) = catalog.For(Session);

        Assert.Equal(("deepseek-v4-pro", ModelEffort.Max), (deepseek!.Id, onDeepSeek));
        Assert.Equal(new ReasoningWire("reasoning_effort", ["low", "high", "max"], ReasoningReplay.ReasoningContentWithTools), deepseek.Reasoning);
        Assert.Equal(("/chat/completions", "deepseek"), (deepseek.ChatPath, deepseek.SecretRef));
        Assert.Contains("low, high, max", notALevel.Message, StringComparison.Ordinal);
        Assert.Equal(("anthropic", ModelEffort.Max), (opus!.Id, kept));
        Assert.Equal("output_config.effort", opus.Reasoning!.EffortPath);
        Assert.Equal(ModelEffort.High, fellBack);
    }

    [Fact]
    public async Task With_two_providers_connected_new_sessions_take_the_first_one_s_preferred_model()
    {
        await using ProviderDirectory both = await DirectoryAsync("deepseek", "anthropic");
        await using ProviderDirectory one = await DirectoryAsync("deepseek");

        CatalogView view = new ModelCatalog(new ModelStore(_folder), directory: both).View();
        CatalogView single = new ModelCatalog(new ModelStore(_folder), directory: one).View();

        // Anthropic's preferred model is Sonnet 5.5: the owner's default is the model that does not run up a bill.
        Assert.Equal("claude-sonnet-5-5", view.Default);
        Assert.Equal("deepseek-v4-pro", single.Default);
        Assert.Equal(ModelEffort.High, new ModelCatalog(new ModelStore(_folder), directory: one).For(null).Effort);
    }

    private static async Task<ProviderDirectory> DirectoryAsync(params string[] keys)
    {
        var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-effort-never-written")), new Keys(keys), new ScriptedEgress((_, _) => throw new InvalidOperationException("nothing is sent")), TimeProvider.System, detector: null, HostProvider.BuiltIn, readLists: false);
        await directory.RefreshAsync([], force: true, Ct);
        return directory;
    }

    /// <summary>A vault that holds a key for each provider named, and says so; it hands none out.</summary>
    private sealed class Keys(string[] names) : ISecretStore
    {
        public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => throw new InvalidOperationException("nothing is stored");

        public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("00000000");

        public ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken) =>
            ValueTask.FromResult(names.Contains(name, StringComparer.Ordinal) ? new SecretStatus(true, "0123abcd") : SecretStatus.Absent);

        public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(false);
    }
}
