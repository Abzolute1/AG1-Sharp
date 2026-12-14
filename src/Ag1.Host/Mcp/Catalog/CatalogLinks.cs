using System.Text.Json;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Which configured servers came from the catalog, and the switches the owner set (the owner's request of 2026-12-03): for each server
/// added from an entry, the entry, its version, the way chosen and where its package was installed; and the servers turned off without
/// being removed. Kept in <c>mcp-catalog/servers.json</c> of the data directory; nothing in it is a secret.
/// </summary>
internal sealed class CatalogLinks
{
    private readonly string _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, CatalogLink> _links;
    private readonly HashSet<string> _off;

    /// <summary>The links of the data directory <paramref name="dataDirectory"/>, read now; a file that cannot be read holds nothing.</summary>
    public CatalogLinks(string dataDirectory)
    {
        _file = Path.Combine(dataDirectory, "mcp-catalog", "servers.json");
        (_links, _off) = Read(_file);
    }

    /// <summary>The link of <paramref name="server"/>, or null for a server added by hand.</summary>
    public CatalogLink? Of(string server)
    {
        lock (_gate)
        {
            return _links.GetValueOrDefault(server);
        }
    }

    /// <summary>The configured server added from <paramref name="id"/>, or null.</summary>
    public string? ServerOf(string id)
    {
        lock (_gate)
        {
            return _links.FirstOrDefault(pair => string.Equals(pair.Value.Id, id, StringComparison.OrdinalIgnoreCase)).Key;
        }
    }

    /// <summary>Whether the owner turned <paramref name="server"/> off.</summary>
    public bool IsOff(string server)
    {
        lock (_gate)
        {
            return _off.Contains(server);
        }
    }

    /// <summary>Records that <paramref name="server"/> was added from the catalog.</summary>
    public void Link(string server, CatalogLink link)
    {
        lock (_gate)
        {
            _links[server] = link;
            _off.Remove(server);
            Write();
        }
    }

    /// <summary>Forgets <paramref name="server"/>: it was removed.</summary>
    public void Forget(string server)
    {
        lock (_gate)
        {
            _links.Remove(server);
            _off.Remove(server);
            Write();
        }
    }

    /// <summary>Turns <paramref name="server"/> on or off; false when it was so already.</summary>
    public bool Switch(string server, bool on)
    {
        lock (_gate)
        {
            bool changed = on ? _off.Remove(server) : _off.Add(server);
            if (changed)
            {
                Write();
            }

            return changed;
        }
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string partial = _file + ".partial";
        using (FileStream stream = File.Create(partial))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("servers");
            foreach ((string server, CatalogLink link) in _links.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject(server);
                writer.WriteString("id", link.Id);
                writer.WriteString("version", link.Version);
                writer.WriteString("option", link.Option);
                writer.WriteString("access", link.Access);
                writer.WriteString("installed", link.Installed);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteStartArray("off");
            foreach (string server in _off.Order(StringComparer.Ordinal))
            {
                writer.WriteStringValue(server);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        File.Move(partial, _file, overwrite: true);
    }

    private static (Dictionary<string, CatalogLink> Links, HashSet<string> Off) Read(string file)
    {
        var links = new Dictionary<string, CatalogLink>(StringComparer.Ordinal);
        var off = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(file))
        {
            return (links, off);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            JsonElement root = document.RootElement;
            if (root.TryGetProperty("servers", out JsonElement servers) && servers.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty server in servers.EnumerateObject())
                {
                    if (CatalogText.Member(server.Value, "id") is { } id && CatalogText.Member(server.Value, "version") is { } version && CatalogText.Member(server.Value, "option") is { } option)
                    {
                        links[server.Name] = new CatalogLink(id, version, option, CatalogText.Member(server.Value, "access"), CatalogText.Member(server.Value, "installed"));
                    }
                }
            }

            foreach (JsonElement name in CatalogText.Items(root, "off", 1_000))
            {
                if (name.ValueKind == JsonValueKind.String)
                {
                    off.Add(name.GetString()!);
                }
            }
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            // A file that cannot be read links nothing: every server reads as added by hand, and on.
        }

        return (links, off);
    }
}
