using System.Text.Json;
using Ag1.Domain.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// A provider's models list read by the catalog's field map (provider setup of 2026-12-03). The answer is untrusted: what does not
/// fit the map is left out, every text is cleaned and cut, and at most <see cref="MaxModels"/> models are kept.
/// </summary>
internal static class ListingReader
{
    /// <summary>The most models kept of one list.</summary>
    public const int MaxModels = 2_000;

    /// <summary>The longest display name kept.</summary>
    public const int MaxName = 80;

    /// <summary>
    /// The models <paramref name="body"/> lists, and whether the list is whole (it does not say there is more); null when the map
    /// names no list, or the body is not one.
    /// </summary>
    public static (IReadOnlyList<ListedModel> Models, bool Complete)? Read(ReadOnlySpan<byte> body, CatalogListing listing, CatalogPricingMap? prices)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.List is null)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
            if (JsonFields.Find(document.RootElement, listing.List) is not { ValueKind: JsonValueKind.Array } list)
            {
                return null;
            }

            var models = new List<ListedModel>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement element in list.EnumerateArray())
            {
                if (models.Count == MaxModels)
                {
                    break;
                }

                if (element.ValueKind == JsonValueKind.Object && Id(JsonFields.Text(element, listing.Id)) is { } id && seen.Add(id))
                {
                    models.Add(Model(element, id, listing, prices));
                }
            }

            bool more = JsonFields.Flag(document.RootElement, listing.HasMore) == true;
            return (models, !more && models.Count < MaxModels);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An id fit to be a profile's model: 1 to 128 printable ASCII characters without spaces; null otherwise.</summary>
    public static string? Id(string? raw) => raw is { Length: > 0 and <= 128 } && raw.All(static c => c is >= '!' and <= '~') ? raw : null;

    /// <summary>A name fit to show: cleaned as a provider's words are, and cut at <see cref="MaxName"/> characters.</summary>
    public static string? Name(string? raw) =>
        Ag1.Providers.ProviderListing.Clean(raw) is { } clean ? clean.Length <= MaxName ? clean : clean[..MaxName] : null;

    private static ListedModel Model(JsonElement element, string id, CatalogListing listing, CatalogPricingMap? prices)
    {
        IReadOnlyList<string>? levels = JsonFields.Levels(element, listing.Levels, listing.LevelsShape);
        string? fallback = JsonFields.Text(element, listing.DefaultLevel);
        return new ListedModel(
            id,
            Name(JsonFields.Text(element, listing.DisplayName)),
            JsonFields.Number(element, listing.ContextWindow, ProviderProfile.MinContextWindow, ProviderProfile.MaxContextWindow),
            JsonFields.Number(element, listing.MaxOutputTokens, 1, ProviderProfile.MaxContextWindow),
            levels,
            levels is not null && fallback is not null && levels.Contains(fallback, StringComparer.Ordinal) ? fallback : null,
            prices is null ? null : Pricing(element, prices));
    }

    /// <summary>The prices a list element gives, per million tokens; null when it gives none.</summary>
    private static CatalogPricing? Pricing(JsonElement element, CatalogPricingMap map)
    {
        decimal scale = 1_000_000m / map.PerTokens;
        decimal? Scaled(string? path) => JsonFields.Price(element, path) is { } price ? decimal.Round(price * scale, 6) : null;
        var pricing = new CatalogPricing(Scaled(map.Input), Scaled(map.Output), Scaled(map.CacheRead), Scaled(map.CacheWrite5m), Scaled(map.CacheWrite1h), map.Currency);
        return pricing is { Input: null, Output: null, CacheRead: null, CacheWrite5m: null, CacheWrite1h: null } ? null : pricing;
    }
}
