namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// The prices per million tokens outside a provider's peak hours (DeepSeek's). A request that touched a peak hour is counted at the
/// peak prices as at most what it cost, since the provider also bills some days off peak that the catalog cannot name.
/// </summary>
/// <param name="PeakHoursUtc">The peak hours, as pairs of the first hour and the hour it ends at, in UTC: <c>[[1,4],[6,10]]</c>.</param>
/// <param name="WeekdaysOnly">Whether only Monday to Friday has peak hours.</param>
/// <param name="Input">Input tokens.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheRead">Cached input tokens read.</param>
/// <param name="CacheWrite5m">Input tokens written to the cache.</param>
internal sealed record CatalogOffPeak(
    IReadOnlyList<IReadOnlyList<int>> PeakHoursUtc,
    bool WeekdaysOnly,
    decimal? Input = null,
    decimal? Output = null,
    decimal? CacheRead = null,
    decimal? CacheWrite5m = null);
