using System.Net;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// Builds a <see cref="DirectorySnapshot"/> from the catalog, the Host's record, the keys the vault holds and the servers found
/// (provider setup of 2026-12-03). A model gets a profile only on a wire this build has; a model the built-in profiles already
/// reach keeps their id, so that a session's choice of one stays the same choice.
/// </summary>
internal static class DirectoryBuilder
{
    /// <summary>The snapshot of this moment.</summary>
    public static DirectorySnapshot Build(ShippedCatalog catalog, ProviderStateStore store, IReadOnlyDictionary<string, SecretStatus> keys, IReadOnlyList<FoundServer> found, IReadOnlyList<ProviderProfile> builtIn)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(store);
        IReadOnlyDictionary<string, bool> shown = store.Shown();
        var providers = new List<ProviderView>();
        foreach (CatalogFile file in CustomServers.All(catalog, store))
        {
            providers.Add(Cloud(catalog, file, store.Get(file.Provider.Id), keys.TryGetValue(file.Provider.Id, out SecretStatus? key) ? key : null, shown, builtIn));
        }

        providers.AddRange(found.Select(server => Local(catalog, server, store.Get(server.ProviderId), shown, builtIn)));
        return new DirectorySnapshot(providers);
    }

    private static ProviderView Cloud(ShippedCatalog catalog, CatalogFile file, ProviderRecord record, SecretStatus? key, IReadOnlyDictionary<string, bool> shown, IReadOnlyList<ProviderProfile> builtIn)
    {
        CatalogProvider provider = file.Provider;
        bool hasKey = key is { Present: true };
        Uri? baseUrl = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal)
            ? Uri.TryCreate(record.BaseUrl, UriKind.Absolute, out Uri? given) ? given : null
            : new Uri(provider.BaseUrl!);
        bool connected = baseUrl is not null && (hasKey || (provider.Kind is ProviderWords.Address && record.KeySavedAt is null));
        IReadOnlyList<ModelFacts> facts = ModelMerge.Merge(catalog, file, record.ModelsFetchedAt is null ? null : record.Models ?? [], record.ModelsComplete == true);
        bool tested = record.TestedAt is not null;
        List<DirectoryModel> models = [.. facts.Select(fact =>
        {
            ProviderProfile? profile = baseUrl is null ? null : ProfileOf(catalog, provider, fact, baseUrl, hasKey, builtIn);
            string id = profile?.Id ?? ProfileIds.For(provider.Id, fact.Model);
            bool available = connected && profile is not null && !string.Equals(fact.Support, ProviderWords.Planned, StringComparison.Ordinal);
            return new DirectoryModel(id, fact, profile, available, shown.TryGetValue(id, out bool on) ? on : fact.ShownByDefault, tested);
        })];
        (string support, string? note) = Best(models.Select(static model => model.Facts).ToList(), provider);
        string label = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal) && baseUrl is not null ? CustomServers.Root(baseUrl) : provider.DisplayName;
        return new ProviderView(provider.Id, label, provider.Kind, support, provider.Note ?? note, !string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal), connected, baseUrl?.GetLeftPart(UriPartial.Authority) ?? string.Empty, record, key?.Fingerprint, models, provider.PreferredModel);
    }

    private static ProviderView Local(ShippedCatalog catalog, FoundServer server, ProviderRecord record, IReadOnlyDictionary<string, bool> shown, IReadOnlyList<ProviderProfile> builtIn)
    {
        CatalogLocalServer kind = server.Server;
        CatalogLocalFile local = catalog.Local;
        List<DirectoryModel> models = [.. server.Models.Select(model =>
        {
            // A template whose word for no reasoning is "off" (Qwen 4: xhigh, high, low and off) has it as the harness's "none", sent as "off".
            string? offWord = model.Levels is { } words && words.Contains("off", StringComparer.Ordinal) && !words.Contains("none", StringComparer.Ordinal) ? "off" : null;
            IReadOnlyList<CatalogLevel> levels = model.Levels is { } said ? ModelMerge.Labelled(catalog, offWord is null ? said : [.. said.Select(static word => string.Equals(word, "off", StringComparison.Ordinal) ? "none" : word)], null) : [];
            string[] choosable = [.. levels.Select(static level => level.Value).Where(static value => ModelEffortWords.TryParse(value, out _))];
            // Its Off carries the card's no-reasoning sampling when the Host knows the model's family (Qwen 4, D-P8-94).
            bool off = choosable.Contains("none", StringComparer.Ordinal);
            ReasoningWire wire = kind.EffortPath is { } path && choosable.Length > 0 ? new ReasoningWire(path, choosable, OffWord: off ? offWord : null, OffSampling: off ? model.OffSampling : null) : ReasoningWire.Silent;
            var facts = new ModelFacts(
                server.ProviderId, model.Id, model.Name, model.ContextWindow, null, null, null,
                levels.Count > 0 ? ProviderWords.Effort : ProviderWords.NoReasoning, levels, null, null, wire.EffortPath is not null,
                levels.Count > 0 && wire.EffortPath is null ? "This build sends no level to this server; the model uses its own default." : null,
                wire, ProviderWords.Ready, null, ShownByDefault: true, new CatalogPricing(Free: true), Known: false, Ag1.Domain.Providers.Pricing.ModelPrice.Nothing);
            int window = model.ContextWindow ?? local.FallbackContextWindow;
            ProviderProfile? matched = kind.PerServer ? builtIn.FirstOrDefault(own => own.Local && string.Equals(own.Origin, server.Origin, StringComparison.Ordinal)) : null;
            int profileWindow = matched?.ContextWindow ?? window;

            // A Qwen 4 answers in up to 65,536 tokens, at most half its window (the owner's "65k it is", row D-P8-105); any other model as before.
            var profile = new ProviderProfile(
                matched?.Id ?? (kind.PerServer ? server.ProviderId : ProfileIds.For("local-" + kind.Kind, model.Id)),
                ProviderProtocol.OpenAiCompat,
                new Uri(server.Origin),
                matched?.Model ?? model.Id,
                profileWindow,
                model.LongAnswers ? Math.Min(Ag1.Kernel.KernelOptions.MaxOutputTokensCeiling, profileWindow / 2) : matched?.MaxOutputTokens ?? Math.Min(local.FallbackMaxOutputTokens, window / 2),
                Local: true,
                Reasoning: wire,
                ChatPath: string.Equals(kind.ChatPath, ProviderProfile.DefaultChatPath, StringComparison.Ordinal) ? null : kind.ChatPath,
                OutputCeiling: model.LongAnswers ? Ag1.Kernel.KernelOptions.MaxOutputTokensCeiling : null);
            ProviderProfile? usable = profile.Check() is null ? profile : null;
            return new DirectoryModel(profile.Id, facts, usable, usable is not null, shown.TryGetValue(profile.Id, out bool on) ? on : true, record.TestedAt is not null);
        })];
        // A program alike to the kind is shown under its own name; its id and profile stay the kind's (2026-12-10).
        return new ProviderView(server.ProviderId, (server.DisplayName ?? kind.DisplayName) + " on this PC", ProviderWords.Local, ProviderWords.Ready, null, NeedsKey: false, Connected: true, server.Origin, record, null, models, null, kind.PerServer);
    }

    /// <summary>The profile that reaches <paramref name="facts"/>' model, or null on a wire this build lacks or when it would not be valid.</summary>
    private static ProviderProfile? ProfileOf(ShippedCatalog catalog, CatalogProvider provider, ModelFacts facts, Uri baseUrl, bool hasKey, IReadOnlyList<ProviderProfile> builtIn)
    {
        if (!CatalogCheck.BuiltWires.Contains(provider.Wire, StringComparer.Ordinal))
        {
            return null;
        }

        string origin = baseUrl.GetLeftPart(UriPartial.Authority);
        ProviderProfile? shipped = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal) ? null : builtIn.FirstOrDefault(own => !own.SelfHosted && string.Equals(own.Origin, origin, StringComparison.Ordinal) && string.Equals(own.Model, facts.Model, StringComparison.Ordinal));
        if (shipped is not null)
        {
            return shipped with { Reasoning = facts.Wire };
        }

        int window = facts.ContextWindow ?? catalog.Local.FallbackContextWindow;
        int output = facts.MaxOutputTokens is { } most && most < window ? most : Math.Min(catalog.Local.FallbackMaxOutputTokens, window / 2);
        (bool local, bool isPrivate) = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal) ? NetworkOf(baseUrl) : (false, false);
        var profile = new ProviderProfile(
            ProfileIds.For(provider.Id, facts.Model),
            ProtocolOf(provider.Wire),
            baseUrl,
            facts.Model,
            window,
            output,
            SecretRef: hasKey ? provider.Id : null,
            Local: local,
            Private: isPrivate,
            Reasoning: facts.Wire,
            ChatPath: string.Equals(provider.Wire, "chat", StringComparison.Ordinal) ? provider.ChatPath : null);
        return profile.Check() is null ? profile : null;
    }

    /// <summary>The protocol of a catalog wire: Anthropic Messages, OpenAI Responses, Gemini, or else Chat Completions.</summary>
    internal static ProviderProtocol ProtocolOf(string wire) => wire switch
    {
        "anthropic" => ProviderProtocol.Anthropic,
        "responses" => ProviderProtocol.OpenAiResponses,
        "gemini" => ProviderProtocol.Gemini,
        _ => ProviderProtocol.OpenAiCompat,
    };

    /// <summary>Where an address the owner gave is: loopback is this machine, a private literal the owner's network, else public.</summary>
    internal static (bool Local, bool Private) NetworkOf(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (string.Equals(url.IdnHost, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return (true, false);
        }

        if (!IPAddress.TryParse(url.IdnHost.Trim('[', ']'), out IPAddress? address))
        {
            return (false, false);
        }

        return IPAddress.IsLoopback(address) ? (true, false) : (false, Egress.PrivateAddresses.IsPrivate(address));
    }

    private static (string Support, string? Note) Best(List<ModelFacts> facts, CatalogProvider provider)
    {
        if (facts.Count == 0)
        {
            return (provider.UnlistedSupport, provider.UnlistedNote);
        }

        foreach (string support in (string[])[ProviderWords.Ready, ProviderWords.Limited, ProviderWords.Planned])
        {
            if (facts.Find(fact => string.Equals(fact.Support, support, StringComparison.Ordinal)) is { } best)
            {
                return (support, best.SupportNote);
            }
        }

        return (provider.UnlistedSupport, provider.UnlistedNote);
    }
}
