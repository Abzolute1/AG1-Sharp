using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Testing.Manifest;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// The key check and its staging (provider setup of 2026-12-03): the key is named by reference only, from the vault or staged for the
/// length of a check and gone after it; OpenRouter's free key endpoint is asked before its list; a provider that cannot be reached is an
/// unreachable check, not a refused key; the Host's record of a provider survives a restart, and a provider is tested once a turn ends.
/// </summary>
public sealed class KeyCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task An_interrupted_change_restores_the_previous_vault_state(bool connected, bool removing, bool lostReply)
    {
        var vault = new Ag1.Host.Tests.Mcp.Catalog.Support.MemorySecrets();
        using var previous = new SecretValue("old-provider-value");
        using var replacement = new SecretValue("new-provider-value");
        if (connected)
        {
            await vault.SetAsync(SecretNames.ProviderKind, "example", previous, Ct);
        }

        vault.LoseNextWriteFor = lostReply ? "example" : null;
        await Assert.ThrowsAsync<IOException>(() => ProviderMethods.CommitKeyAsync(vault, vault, "example", removing ? null : replacement,
            () => throw new IOException("Failed to persist provider settings"), Ct));
        Assert.Equal(connected ? "old-provider-value" : null, vault.Values.GetValueOrDefault("provider/example"));
    }

    [Fact]
    public void An_unreadable_provider_list_is_preserved_and_a_failed_write_cannot_publish_memory_only_changes()
    {
        string folder = TestManifest.CreateFolder("ag1s-provider-state-");
        try
        {
            string file = Path.Combine(folder, "provider-state.json");
            File.WriteAllText(file, "{");
            var damaged = new ProviderStateStore(folder);
            Assert.Throws<Ag1.Domain.Errors.Ag1Exception>(damaged.PrepareChange);
            Assert.Equal("{", File.ReadAllText(file));

            File.Delete(file);
            var store = new ProviderStateStore(folder);
            Directory.CreateDirectory(file + ".new");
            Assert.Throws<Ag1.Domain.Errors.Ag1Exception>(() => store.Show("model", true));
            Assert.Empty(store.Shown());
            Assert.False(File.Exists(file));
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_staged_key_is_read_by_its_one_time_reference_only_while_it_is_staged()
    {
        var inner = new InMemoryVault(Redactor.Shared);
        inner.Set("anthropic", "sk-stored-key-000000000");
        var staging = new StagingVault(inner);
        using var typed = new SecretValue("sk-staged-key-111111111");

        string reference;
        using (StagingVault.Staged staged = staging.Stage(typed))
        {
            reference = staged.Reference;
            using SecretValue? read = await staging.TryGetAsync(reference, Ct);
            Assert.Equal("sk-staged-key-111111111", read!.Use(static span => new string(span)));
        }

        using SecretValue? stored = await staging.TryGetAsync("anthropic", Ct);
        Assert.StartsWith(StagingVault.Mark, reference, StringComparison.Ordinal);
        Assert.Null(await staging.TryGetAsync(reference, Ct));
        Assert.Equal("sk-stored-key-000000000", stored!.Use(static span => new string(span)));
        Assert.Equal("[redacted]", Redactor.Shared.Redact("sk-staged-key-111111111"));
        Assert.Equal(SecretValue.Shown, typed.ToString());
        Assert.NotNull(SecretNames.Refusal(SecretNames.ProviderKind, reference));
    }

    [Fact]
    public async Task OpenRouter_s_free_key_endpoint_is_asked_before_its_list_with_the_key_by_reference()
    {
        CatalogProvider openRouter = ShippedCatalog.Shipped.Find("openrouter")!.Provider;
        var egress = new ScriptedEgress((request, _) => Task.FromResult(ScriptedEgress.Response(
            new MemoryStream(Encoding.UTF8.GetBytes(request.Uri.AbsolutePath.EndsWith("/key", StringComparison.Ordinal) ? """{"data":{}}""" : """{"data":[{"id":"vendor/model-a","reasoning":{"supported_efforts":["high","low"]}}]}""")),
            contentType: "application/json")));
        var baseUrl = new Uri(openRouter.BaseUrl!);

        CheckResult result = await KeyCheck.RunAsync(egress, TimeProvider.System, openRouter, baseUrl, ProviderDirectory.ScopeOf(openRouter, baseUrl), "openrouter", Ct);

        Assert.Equal(["https://openrouter.ai/api/v1/key", "https://openrouter.ai/api/v1/models/user"], egress.Sent.Select(static sent => sent.Uri.AbsoluteUri), StringComparer.Ordinal);
        Assert.All(egress.Sent, static sent => Assert.Equal(new SecretHeader("authorization", "openrouter", "Bearer "), Assert.Single(sent.SecretHeaders)));
        Assert.All(egress.Sent, static sent => Assert.DoesNotContain(sent.Headers, static header => header.Key.Equals("authorization", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(ProviderWords.CheckOk, result.Check);
        ListedModel model = Assert.Single(result.Models!);
        Assert.Equal(["high", "low"], model.Levels!, StringComparer.Ordinal);
        ModelFacts facts = ModelMerge.Merge(ShippedCatalog.Shipped, ShippedCatalog.Shipped.Find("openrouter")!, result.Models, result.Complete).Single();
        Assert.Equal(["low", "high"], facts.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        Assert.Equal((false, ProviderWords.Limited), (facts.Controllable, facts.Support));
        Assert.Equal(ReasoningWire.Silent, facts.Wire);
    }

    [Theory]
    [InlineData("AG1-PRV-014", ProviderWords.CheckUnreachable)]
    [InlineData("AG1-PRV-021", ProviderWords.CheckUnreachable)]
    [InlineData("AG1-PRV-011", ProviderWords.CheckFailed)]
    public async Task A_provider_that_cannot_be_reached_is_unreachable_and_a_refused_origin_a_failure(string code, string check)
    {
        CatalogProvider deepseek = ShippedCatalog.Shipped.Find("deepseek")!.Provider;
        ErrorCode error = ((ErrorCode[])[ErrorCodes.ProviderConnectFailed, ErrorCodes.ProviderTimedOut, ErrorCodes.ProviderOriginRefused]).Single(one => string.Equals(one.Value, code, StringComparison.Ordinal));
        var egress = new ScriptedEgress((_, _) => Task.FromException<EgressResponse>(new Ag1Exception(error, "No connection to https://api.deepseek.com came about.")));
        var baseUrl = new Uri(deepseek.BaseUrl!);

        CheckResult result = await KeyCheck.RunAsync(egress, TimeProvider.System, deepseek, baseUrl, ProviderDirectory.ScopeOf(deepseek, baseUrl), "deepseek", Ct);

        Assert.Equal((check, (IReadOnlyList<ListedModel>?)null), (result.Check, result.Models));
        Assert.Contains("api.deepseek.com", result.Words, StringComparison.Ordinal);
        Assert.Equal("https://api.deepseek.com/models", Assert.Single(egress.Sent).Uri.AbsoluteUri);
    }

    [Fact]
    public void The_Host_s_record_of_a_provider_survives_a_restart_and_holds_no_key()
    {
        string folder = TestManifest.CreateFolder("ag1s-state-");
        try
        {
            var first = new ProviderStateStore(folder);
            var when = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
            first.Update("deepseek", record => record with { KeySavedAt = when, Check = ProviderWords.CheckOk, Models = [new ListedModel("deepseek-v4-pro", ContextWindow: 1_000_000)], ModelsFetchedAt = when, ModelsComplete = true });
            first.Show("deepseek-v4-pro", false);

            var second = new ProviderStateStore(folder);
            ProviderRecord read = second.Get("deepseek");

            Assert.Equal((when, ProviderWords.CheckOk, true), (read.KeySavedAt, read.Check, read.ModelsComplete));
            Assert.Equal(1_000_000, Assert.Single(read.Models!).ContextWindow);
            Assert.False(second.Shown()["deepseek-v4-pro"]);
            Assert.Equal(new ProviderRecord(), second.Get("mistral"));
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_provider_is_tested_once_a_turn_with_it_ends_and_its_record_says_when()
    {
        string folder = TestManifest.CreateFolder("ag1s-tested-");
        try
        {
            var store = new ProviderStateStore(folder);
            await using var directory = new ProviderDirectory(ShippedCatalog.Shipped, store, new NoSecrets(), new ScriptedEgress((_, _) => throw new InvalidOperationException("nothing is sent")), TimeProvider.System, detector: null, HostProvider.BuiltIn, readLists: false);
            ProviderProfile deepseek = new("deepseek-v4-pro", ProviderProtocol.OpenAiCompat, new Uri("https://api.deepseek.com"), "deepseek-v4-pro", 1_000_000, 8_192, SecretRef: "deepseek");

            Assert.False(directory.Snapshot().Provider("deepseek")!.Models[0].Tested);
            directory.MarkTested(deepseek);
            DateTimeOffset? at = store.Get("deepseek").TestedAt;
            directory.MarkTested(deepseek);

            Assert.NotNull(at);
            Assert.Equal(at, store.Get("deepseek").TestedAt);
            Assert.True(directory.Snapshot().Provider("deepseek")!.Models[0].Tested);
            Assert.Null(store.Get("anthropic").TestedAt);
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }

    /// <summary>A vault that holds nothing, for a directory that only needs to be asked.</summary>
    private sealed class NoSecrets : Ag1.Domain.Ports.ISecretStore
    {
        public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => throw new InvalidOperationException("nothing is stored");

        public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("00000000");

        public ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(SecretStatus.Absent);

        public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(false);
    }
}
