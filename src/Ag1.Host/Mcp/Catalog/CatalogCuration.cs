using System.Text.Json;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The curated list GitHub keeps of MCP servers (the GitHub MCP Registry, <c>api.mcp.github.com</c>), as this build ships it in the
/// snapshot's <c>curated</c> list (2026-12-03): its records in GitHub's order, most starred first, each with the stars GitHub counted when
/// the copy was made. The rank and the stars come from that list alone, never from a record the official registry serves, whose
/// <c>_meta</c> its publisher writes. The official registry is read again at run time; the curated list only with a new build.
/// </summary>
internal static class CatalogCuration
{
    /// <summary>Where a curated record of the snapshot carries its stars, in the record's outer <c>_meta</c>.</summary>
    public const string MetaKey = "ag1.curated";

    /// <summary>The most servers a publisher lists before its servers count as bulk (<see cref="CatalogEntry.Bulk"/>).</summary>
    public const int BulkPublisher = 100;

    /// <summary>The curated entries of the snapshot <paramref name="root"/>, in rank order, each with its rank from 1 and its stars.</summary>
    public static IReadOnlyList<CatalogEntry> Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("curated", out JsonElement curated) || curated.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var ranks = new Dictionary<string, (int Rank, int Stars)>(StringComparer.OrdinalIgnoreCase);
        int rank = 0;
        foreach (JsonElement item in curated.EnumerateArray())
        {
            rank++;
            string? id = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("server", out JsonElement server) ? CatalogText.Member(server, "name") : null;
            JsonElement meta = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("_meta", out JsonElement outer) && outer.ValueKind == JsonValueKind.Object
                && outer.TryGetProperty(MetaKey, out JsonElement mine) ? mine : default;
            int stars = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("stars", out JsonElement count) && count.TryGetInt32(out int value) && value >= 0 ? value : 0;
            if (id is not null)
            {
                ranks.TryAdd(id, (rank, stars));
            }
        }

        return [.. RegistryReader.Read(curated).Entries
            .Where(entry => ranks.ContainsKey(entry.Id))
            .Select(entry => entry with { Rank = ranks[entry.Id].Rank, Stars = ranks[entry.Id].Stars })
            .OrderBy(static entry => entry.Rank)];
    }
}
