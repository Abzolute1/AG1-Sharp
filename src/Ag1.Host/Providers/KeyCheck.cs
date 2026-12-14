using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// The check of a provider's key (provider setup of 2026-12-03): a read-only GET of its free models endpoint (OpenRouter's key-info
/// endpoint first) through the pinned provider egress, with the key named by reference only. The provider's own words about a failure
/// are kept, cleaned; a good answer's list of models is read by the catalog's map.
/// </summary>
internal static class KeyCheck
{
    /// <summary>Checks the key <paramref name="secretRef"/> names (none for an address without one) at <paramref name="baseUrl"/>.</summary>
    public static async Task<CheckResult> RunAsync(IEgressClient egress, TimeProvider time, CatalogProvider provider, Uri baseUrl, EgressScope scope, string? secretRef, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(baseUrl);
        CatalogListing? listing = provider.Listing;
        if (listing is null)
        {
            return new CheckResult(ProviderWords.CheckFailed, "This provider has no endpoint to check a key with.", null, Complete: false);
        }

        try
        {
            if (listing.CheckPath is { } checkPath)
            {
                ListingAnswer checkedKey = await GetAsync(egress, time, provider, baseUrl, scope, secretRef, checkPath, cancellationToken).ConfigureAwait(false);
                if (!checkedKey.Ok)
                {
                    return Failed(checkedKey);
                }
            }

            ListingAnswer answer = await GetAsync(egress, time, provider, baseUrl, scope, secretRef, listing.Path, cancellationToken).ConfigureAwait(false);
            if (!answer.Ok)
            {
                return Failed(answer);
            }

            (IReadOnlyList<ListedModel> Models, bool Complete)? read = answer.Body is { } body ? ListingReader.Read(body.Span, listing, provider.PricingFromModelsEndpoint) : null;
            return new CheckResult(ProviderWords.CheckOk, null, read?.Models, read?.Complete ?? false);
        }
        catch (Ag1Exception failed) when (!cancellationToken.IsCancellationRequested)
        {
            // The egress's and the listing's messages were redacted where they were raised.
            bool unreachable = failed.Code == ErrorCodes.ProviderConnectFailed || failed.Code == ErrorCodes.ProviderTransferFailed || failed.Code == ErrorCodes.ProviderTimedOut || failed.Code == ErrorCodes.OfflineViolation;
            return new CheckResult(unreachable ? ProviderWords.CheckUnreachable : ProviderWords.CheckFailed, ProviderListing.Clean(failed.Message), null, Complete: false);
        }
    }

    /// <summary>The address of <paramref name="path"/> under <paramref name="baseUrl"/>: a path in the base URL is kept.</summary>
    public static Uri Under(Uri baseUrl, string path)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return new Uri(baseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/') + path);
    }

    private static Task<ListingAnswer> GetAsync(IEgressClient egress, TimeProvider time, CatalogProvider provider, Uri baseUrl, EgressScope scope, string? secretRef, string path, CancellationToken cancellationToken)
    {
        KeyValuePair<string, string>[] headers = [new("accept", "application/json"), .. (provider.Auth.Headers ?? []).Select(static header => new KeyValuePair<string, string>(header.Name, header.Value))];
        SecretHeader[] secrets = secretRef is null ? [] : [new SecretHeader(provider.Auth.Header, secretRef, provider.Auth.Prefix)];
        return ProviderListing.GetAsync(egress, new EgressRequest("GET", Under(baseUrl, path), headers, secrets, Body: null, scope), time, cancellationToken);
    }

    private static CheckResult Failed(ListingAnswer answer)
    {
        string words = answer.Words ?? $"HTTP {answer.Status}";
        return new CheckResult(answer.KeyRefused ? ProviderWords.CheckRefused : ProviderWords.CheckFailed, answer.Words is null ? words : $"HTTP {answer.Status}: {words}", null, Complete: false);
    }
}
