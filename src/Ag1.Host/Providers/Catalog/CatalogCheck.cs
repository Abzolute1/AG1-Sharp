using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;

namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// The rules every catalog file keeps (provider setup of 2026-12-03), so that what the picker offers and what the wire sends agree:
/// ids are unique and well formed; a level a model defaults to is one of its levels; a level this build sends is one of the effort
/// words a session can choose; a model is ready only on a wire this build has; replay is asked only where an adapter does it; and
/// nothing unknown is given a value it does not have. The first broken rule is raised with the file and the model it is in.
/// </summary>
internal static class CatalogCheck
{
    /// <summary>The wires this build has an adapter for.</summary>
    public static readonly IReadOnlyList<string> BuiltWires = ["anthropic", "chat", "responses", "gemini"];

    private static readonly string[] Wires = ["anthropic", "chat", "responses", "gemini"];
    private static readonly string[] Supports = ["ready", "limited", "planned"];
    private static readonly string[] Kinds = ["effort", "toggle+effort", "level", "unknown"];
    private static readonly string[] Replays = ["signedThinking", "reasoningContentWithTools", "encryptedReasoning", "responseItems", "thoughtSignatures", "none"];

    /// <summary>Checks every file.</summary>
    /// <exception cref="InvalidOperationException">The first rule broken, named.</exception>
    public static void Check(IReadOnlyList<CatalogFile> files, CatalogLocalFile local)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(local);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (CatalogFile file in files)
        {
            CatalogProvider provider = file.Provider;
            Require(file.Version == 1, provider.Id, "its version is 1");
            Require(ids.Add(provider.Id), provider.Id, "its id is unique");
            CheckProvider(provider);
            var models = new HashSet<string>(StringComparer.Ordinal);
            foreach (CatalogModel model in file.Models ?? [])
            {
                Require(models.Add(model.Id), provider.Id, $"model '{model.Id}' is listed once");
                CheckModel(provider, model);
            }

            Require(
                provider.PreferredModel is null || (file.Models ?? []).Any(model => string.Equals(model.Id, provider.PreferredModel, StringComparison.Ordinal) && !string.Equals(model.Support, "planned", StringComparison.Ordinal)),
                provider.Id,
                "its preferred model is one of its models that is not planned");
        }

        CheckLocal(local);
    }

    private static void CheckProvider(CatalogProvider provider)
    {
        string id = provider.Id;
        Require(provider.Id.Length is > 0 and <= 32 && provider.Id.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'), id, "its id is lower-case letters, digits and '-'");
        Require(provider.DisplayName.Length is > 0 and <= 64, id, "its display name is 1 to 64 characters");
        Require(provider.Kind is "cloud" or "address", id, "its kind is cloud or address");
        Require(Wires.Contains(provider.Wire, StringComparer.Ordinal), id, "its wire is anthropic, chat, responses or gemini");
        if (string.Equals(provider.Kind, "cloud", StringComparison.Ordinal))
        {
            Require(Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out Uri? url) && string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) && url.Port == 443 && url.Query.Length == 0, id, "a cloud provider's base URL is https on port 443, without a query");
        }
        else
        {
            Require(provider.BaseUrl is null, id, "an address's base URL is the owner's, so the catalog gives none");
        }

        if (string.Equals(provider.Wire, "chat", StringComparison.Ordinal))
        {
            Require(provider.ChatPath is { Length: > 1 } path && path[0] == '/', id, "a chat provider names its chat path");
            Require(provider.Auth is { Header: "authorization", Prefix: "Bearer " }, id, "a chat provider is sent its key as authorization: Bearer, which the chat adapter sends");
        }

        if (string.Equals(provider.Wire, "responses", StringComparison.Ordinal))
        {
            Require(provider.Auth is { Header: "authorization", Prefix: "Bearer " }, id, "a Responses provider is sent its key as authorization: Bearer, which the Responses adapter sends");
        }

        if (string.Equals(provider.Wire, "gemini", StringComparison.Ordinal))
        {
            Require(provider.Auth is { Header: "x-goog-api-key", Prefix: "" }, id, "a Gemini provider is sent its key as x-goog-api-key, which the Gemini adapter sends");
        }

        if (string.Equals(provider.Wire, "anthropic", StringComparison.Ordinal))
        {
            Require(string.Equals(provider.Auth.Header, "x-api-key", StringComparison.Ordinal) && provider.Auth.Headers?.Any(static header => header is { Name: "anthropic-version", Value: AnthropicRequest.Version }) == true, id, "the Anthropic provider is sent x-api-key and the anthropic-version the adapter sends");
        }

        Require(provider.Auth.Header.Length > 0 && provider.Auth.Header.All(static c => char.IsAsciiLetterLower(c) || c == '-'), id, "its key header is a lower-case header name");
        Require(Supports.Contains(provider.UnlistedSupport, StringComparer.Ordinal) && string.Equals(provider.UnlistedSupport, "ready", StringComparison.Ordinal) == (provider.UnlistedNote is null), id, "its unlisted support is a support word, with a note unless ready");
        Require(BuiltWires.Contains(provider.Wire, StringComparer.Ordinal) || string.Equals(provider.UnlistedSupport, "planned", StringComparison.Ordinal), id, "a provider on a wire this build lacks has only planned models");
        if (provider.Listing is { } listing)
        {
            Require(IsPath(listing.Path) && (listing.CheckPath is null || IsPath(listing.CheckPath)), id, "its listing paths begin with '/'");
            Require((listing.List is null) == (listing.Id is null), id, "its listing names a list and an id together, or neither");
            Require(listing.Levels is null ? listing.LevelsShape is null : listing.LevelsShape is "array" or "supportedFlags", id, "its listing's levels have a shape, array or supportedFlags");
        }

        if (provider.PricingFromModelsEndpoint is { } map)
        {
            Require(map.PerTokens > 0 && map.Currency.Length == 3, id, "its price map names a currency and how many tokens a price is for");
        }

        CheckCaching(provider.Caching, id);
    }

    private static void CheckModel(CatalogProvider provider, CatalogModel model)
    {
        string where = $"{provider.Id}, model '{model.Id}'";
        Require(model.Id.Length is > 0 and <= 128 && model.Id.All(static c => c is >= '!' and <= '~'), where, "its id is 1 to 128 printable ASCII characters");
        Require(model.DisplayName.Length is > 0 and <= 80, where, "its display name is 1 to 80 characters");
        Require(model.ContextWindow is null or (>= ProviderProfile.MinContextWindow and <= ProviderProfile.MaxContextWindow), where, "its context window is within a profile's bounds");
        Require(model.MaxOutputTokens is null or > 0 && (model.ContextWindow is null || model.MaxOutputTokens is null || model.MaxOutputTokens < model.ContextWindow), where, "its output limit is positive and below its window");
        Require(Supports.Contains(model.Support, StringComparer.Ordinal) && string.Equals(model.Support, "ready", StringComparison.Ordinal) == (model.SupportNote is null), where, "its support is a support word, with a note unless ready");
        Require(BuiltWires.Contains(provider.Wire, StringComparer.Ordinal) || string.Equals(model.Support, "planned", StringComparison.Ordinal), where, "a model on a wire this build lacks is planned");
        Require(!string.Equals(model.Support, "ready", StringComparison.Ordinal) || model.Tools != false, where, "a ready model takes tools");

        CatalogReasoning reasoning = model.Reasoning;
        Require(Kinds.Contains(reasoning.Kind, StringComparer.Ordinal), where, "its reasoning kind is effort, toggle+effort, level or unknown");
        IReadOnlyList<CatalogLevel> levels = reasoning.Levels ?? [];
        Require(levels.All(static level => level.Value.Length is > 0 and <= 16 && level.Value.All(char.IsAsciiLetterLower) && level.Label.Length is > 0 and <= 32), where, "each level is a lower-case word with a label");
        Require(levels.Select(static level => level.Value).Distinct(StringComparer.Ordinal).Count() == levels.Count, where, "its levels are distinct");
        Require(reasoning.Default is null || levels.Any(level => string.Equals(level.Value, reasoning.Default, StringComparison.Ordinal)), where, "its default level is one of its levels");
        Require(!string.Equals(reasoning.Kind, "unknown", StringComparison.Ordinal) || (levels.Count == 0 && reasoning.Request is null), where, "an unknown reasoning has no levels and no request");

        if (reasoning.Request is { } request)
        {
            Require(Wires.Contains(request.Wire, StringComparer.Ordinal), where, "its request's wire is anthropic, chat, responses or gemini");
            Require(request.Effort is null || IsMember(request.Effort), where, "its request member is a dotted path of letters, digits and '_'");
            Require(request.Toggle is null || IsMember(request.Toggle), where, "its toggle member is a dotted path of letters, digits and '_'");
        }

        if (Controllable(provider, model))
        {
            // A level this build sends is one a session can choose (the effort words), and one the model has.
            Require(levels.Count > 0 && levels.All(static level => ModelEffortWords.TryParse(level.Value, out _)), where, $"a level sent on the wire is one of {string.Join(", ", ModelEffortWords.Every)}");
            Require(new ReasoningWire(model.Reasoning.Request!.Effort, []).Check() is null, where, "a member this build sends is a dotted lower-case path");
        }

        if (reasoning.Continuity is { } continuity)
        {
            Require(Replays.Contains(continuity.Replay, StringComparer.Ordinal), where, "its continuity's replay is one of those known");
            Require(!string.Equals(continuity.Replay, "reasoningContentWithTools", StringComparison.Ordinal) || string.Equals(provider.Wire, "chat", StringComparison.Ordinal), where, "reasoning_content is replayed on the chat wire only");
            Require(!string.Equals(continuity.Replay, "signedThinking", StringComparison.Ordinal) || string.Equals(provider.Wire, "anthropic", StringComparison.Ordinal), where, "signed thinking is replayed on the Anthropic wire only");
            Require(!string.Equals(continuity.Replay, "responseItems", StringComparison.Ordinal) || provider.Wire is "responses" or "chat", where, "reasoning items are replayed on the Responses wire, and never sent on the chat wire");
            Require(!string.Equals(continuity.Replay, "thoughtSignatures", StringComparison.Ordinal) || string.Equals(provider.Wire, "gemini", StringComparison.Ordinal), where, "thought signatures are replayed on the Gemini wire only");
        }

        if (model.Pricing is { } pricing)
        {
            // Prices as the cost meter reads them (2026-12-03): each with its currency, the day it was read and its page, rates of at
            // most six decimals, periods that do not overlap.
            Require(CatalogPrices.Problem(pricing, model.PricingLater) is null, where, $"its prices are readable ({CatalogPrices.Problem(pricing, model.PricingLater)})");
        }

        Require(model.PricingLater is null || model.Pricing is not null, where, "later prices follow a price of now");

        CheckCaching(model.Caching, where);
    }

    /// <summary>Whether this build sends <paramref name="model"/>'s level: its request is on its provider's wire, which this build has, and it is not planned.</summary>
    public static bool Controllable(CatalogProvider provider, CatalogModel model)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        return model.Reasoning.Request is { Effort: not null } request
            && string.Equals(request.Wire, provider.Wire, StringComparison.Ordinal)
            && BuiltWires.Contains(provider.Wire, StringComparer.Ordinal)
            && !string.Equals(model.Support, "planned", StringComparison.Ordinal)
            && model.Reasoning.Levels is { Count: > 0 };
    }

    private static void CheckCaching(CatalogCaching? caching, string where)
    {
        if (caching is not null)
        {
            decimal?[] multipliers = [caching.ReadMultiplier, caching.Write5mMultiplier, caching.Write1hMultiplier];
            Require(multipliers.All(static multiplier => multiplier is null or > 0) && caching.MinTokens is null or > 0, where, "its caching multipliers and minimum are positive");
        }
    }

    private static void CheckLocal(CatalogLocalFile local)
    {
        Require(local.Version == 1, "local-servers", "its version is 1");
        Require(local.FallbackContextWindow is >= ProviderProfile.MinContextWindow and <= ProviderProfile.MaxContextWindow && local.FallbackMaxOutputTokens > 0 && local.FallbackMaxOutputTokens < local.FallbackContextWindow, "local-servers", "its fallback window and output limit are a profile's");
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (CatalogLocalServer server in local.Servers)
        {
            string where = $"local-servers, {server.Kind}";
            Require(kinds.Add(server.Kind) && server.Kind.Length is > 0 and <= 16 && server.Kind.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)), where, "its kind is a unique word of lower-case letters and digits");
            Require(server.Ports.Count > 0 && server.Ports.All(static port => port is > 0 and < 65536), where, "its ports are ports");
            Require(IsPath(server.Models.Path) && IsPath(server.ChatPath) && (server.Context is null || IsPath(server.Context.Path)) && (server.Levels is null || IsPath(server.Levels.Path)), where, "its paths begin with '/'");
            Require(server.EffortPath is null || new ReasoningWire(server.EffortPath, []).Check() is null, where, "its effort member is a dotted lower-case path");
            Require(server.OffInTemplate is null || (IsPath(server.OffInTemplate.Path) && IsMember(server.OffInTemplate.Field) && IsMember(server.OffInTemplate.Member) && !server.OffInTemplate.Member.Contains('.', StringComparison.Ordinal)
                && server.OffInTemplate.Word.Length is > 0 and <= 16 && server.OffInTemplate.Word.All(char.IsAsciiLetterLower)), where, "its template test reads a path, names one variable and a lower-case word");
            Require(server.ModelFile is null || (IsPath(server.ModelFile.Path) && IsMember(server.ModelFile.Field)), where, "its model file is a member of a path");
            foreach (CatalogAlike alike in server.Alike ?? [])
            {
                string alikeWhere = $"{where}, alike '{alike.DisplayName}'";
                Require(alike.DisplayName.Length is > 0 and <= 32 && alike.DisplayName.All(static c => !char.IsControl(c)), alikeWhere, "its display name is 1 to 32 printable characters");
                Require(IsPath(alike.Is.Path) && IsMember(alike.Is.Field) && alike.Is.Prefix.Length is > 0 and <= 32 && alike.Is.Prefix.All(static c => c is >= ' ' and <= '~'), alikeWhere, "its test reads a member of a path and names a prefix of 1 to 32 printable ASCII characters");
                Require(alike.LevelsInTemplate is null || (IsPath(alike.LevelsInTemplate.Path) && IsMember(alike.LevelsInTemplate.Field) && IsMember(alike.LevelsInTemplate.Member) && !alike.LevelsInTemplate.Member.Contains('.', StringComparison.Ordinal)), alikeWhere, "its template's levels are read from a member of a path and name one variable");
                Require(alike.Family is null || (IsPath(alike.Family.Path) && IsMember(alike.Family.Field)), alikeWhere, "its family is a member of a path");
            }
        }
    }

    private static bool IsMember(string path) =>
        path.Length is > 0 and <= ReasoningWire.MaxPath && path.Split('.').All(static part => part.Length > 0 && part.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_'));

    private static bool IsPath(string path) => path is { Length: > 1 } && path[0] == '/' && !path.Contains("//", StringComparison.Ordinal);

    private static void Require(bool holds, string where, string rule)
    {
        if (!holds)
        {
            throw new InvalidOperationException($"The provider catalog is not valid: in {where}, {rule}.");
        }
    }
}
