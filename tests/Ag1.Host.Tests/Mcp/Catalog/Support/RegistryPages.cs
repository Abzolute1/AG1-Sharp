using System.Text.Json;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>Registry answers as the official registry writes them (API v0.1, 2026-12-03), and a folder of the test's own.</summary>
internal static class RegistryPages
{
    /// <summary>The address of a page, as a refresh asks for it.</summary>
    public static string Url(string? cursor = null) =>
        CatalogRefresher.Registry + "/v0.1/servers?limit=100&version=latest" + (cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor));

    /// <summary>The address of a page of the changes since <paramref name="from"/>, as a refresh of a kept copy asks for it.</summary>
    public static string Since(DateTimeOffset from, string? cursor = null) =>
        CatalogRefresher.Registry + "/v0.1/servers?limit=100&version=latest&updated_since="
        + Uri.EscapeDataString(from.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))
        + (cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor));

    /// <summary>A page holding <paramref name="items"/>, followed by <paramref name="next"/>.</summary>
    public static string Page(string? next, params string[] items) =>
        "{\"servers\":[" + string.Join(',', items) + "],\"metadata\":{\"count\":" + items.Length + (next is null ? string.Empty : ",\"nextCursor\":" + Quote(next)) + "}}";

    /// <summary>One server: its record and the official metadata.</summary>
    public static string Item(string name, string description, string version = "1.0.0", string server = "", string status = "active", string published = "2026-11-01T00:00:00Z", bool latest = true) =>
        "{\"server\":{\"name\":" + Quote(name) + ",\"description\":" + Quote(description) + ",\"version\":" + Quote(version) + server
        + "},\"_meta\":{\"io.modelcontextprotocol.registry/official\":{\"status\":\"" + status + "\",\"publishedAt\":\"" + published + "\",\"updatedAt\":\"" + published + "\",\"isLatest\":" + (latest ? "true" : "false") + "}}}";

    /// <summary>A remote over streamable HTTP at <paramref name="url"/>, with <paramref name="headers"/> as JSON.</summary>
    public static string Remote(string url, string headers = "[]") =>
        ",\"remotes\":[{\"type\":\"streamable-http\",\"url\":" + Quote(url) + ",\"headers\":" + headers + "}]";

    /// <summary>An npm package at <paramref name="version"/>, with <paramref name="environment"/> as JSON.</summary>
    public static string Npm(string identifier, string version, string environment = "[]") =>
        ",\"packages\":[{\"registryType\":\"npm\",\"identifier\":" + Quote(identifier) + ",\"version\":" + Quote(version) + ",\"transport\":{\"type\":\"stdio\"},\"environmentVariables\":" + environment + "}]";

    /// <summary>A JSON string of <paramref name="text"/>.</summary>
    public static string Quote(string text) => "\"" + JsonEncodedText.Encode(text).Value + "\"";

    /// <summary>The entries of one page, read as the catalog reads them.</summary>
    public static IReadOnlyList<CatalogEntry> Read(string page)
    {
        using JsonDocument document = JsonDocument.Parse(page);
        return RegistryReader.Read(document.RootElement.GetProperty("servers")).Entries;
    }
}
