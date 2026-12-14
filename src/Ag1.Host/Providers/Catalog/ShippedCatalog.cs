using System.Text.Json;

namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// The provider catalog this build ships (provider setup of 2026-12-03): one embedded file per provider and one of the model
/// servers looked for on this PC, read once and checked with <see cref="CatalogCheck"/>, so that a broken file stops the build's tests
/// and the Host's start with a message that names the file, the model and the fault. No model id is in code: they are all here.
/// </summary>
internal sealed class ShippedCatalog
{
    private const string Prefix = "Ag1.Host.Providers.Catalog.";
    private const string LocalName = "local-servers.json";

    private static readonly Lazy<ShippedCatalog> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>A catalog of <paramref name="files"/> and <paramref name="local"/>, checked.</summary>
    /// <exception cref="InvalidOperationException">A file breaks a rule; the message names it.</exception>
    public ShippedCatalog(IReadOnlyList<CatalogFile> files, CatalogLocalFile local)
    {
        CatalogCheck.Check(files, local);
        Files = files;
        Local = local;
        Labels = files.SelectMany(static file => file.Models ?? []).SelectMany(static model => model.Reasoning.Levels ?? [])
            .GroupBy(static level => level.Value, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First().Label, StringComparer.Ordinal);
    }

    /// <summary>The catalog this build ships.</summary>
    /// <exception cref="InvalidOperationException">A shipped file is missing or breaks a rule: a broken build.</exception>
    public static ShippedCatalog Shipped => Loaded.Value;

    /// <summary>Every provider's file, in the order the Settings page shows them.</summary>
    public IReadOnlyList<CatalogFile> Files { get; }

    /// <summary>The model servers looked for on this PC.</summary>
    public CatalogLocalFile Local { get; }

    /// <summary>The label of each level word the catalog names, for a level a provider reports at run time.</summary>
    public IReadOnlyDictionary<string, string> Labels { get; }

    /// <summary>The order of the providers on the Settings page, by id.</summary>
    public static IReadOnlyList<string> Order { get; } =
        ["anthropic", "openai", "google", "xai", "deepseek", "mistral", "moonshot", "openrouter", "openai-compatible"];

    /// <summary>The file of the provider <paramref name="id"/>, or null.</summary>
    public CatalogFile? Find(string id) => Files.FirstOrDefault(file => string.Equals(file.Provider.Id, id, StringComparison.Ordinal));

    /// <summary>The label of <paramref name="level"/>: the catalog's, else the word with a capital.</summary>
    public string LabelOf(string level) =>
        Labels.TryGetValue(level, out string? label) ? label : level.Length == 0 ? level : char.ToUpperInvariant(level[0]) + level[1..];

    /// <summary>Reads one catalog file.</summary>
    /// <exception cref="InvalidOperationException">It is not valid JSON of the catalog's form.</exception>
    public static CatalogFile ReadFile(ReadOnlySpan<byte> utf8, string name)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8, CatalogJsonContext.Default.CatalogFile) ?? throw new InvalidOperationException($"The catalog file {name} is empty.");
        }
        catch (JsonException malformed)
        {
            throw new InvalidOperationException($"The catalog file {name} is not of the catalog's form: {malformed.Message}", malformed);
        }
    }

    private static ShippedCatalog Load()
    {
        var files = new List<CatalogFile>();
        foreach (string id in Order)
        {
            string name = id + ".json";
            files.Add(ReadFile(Resource(name), name));
        }

        CatalogLocalFile local;
        try
        {
            local = JsonSerializer.Deserialize(Resource(LocalName), CatalogJsonContext.Default.CatalogLocalFile) ?? throw new InvalidOperationException($"The catalog file {LocalName} is empty.");
        }
        catch (JsonException malformed)
        {
            throw new InvalidOperationException($"The catalog file {LocalName} is not of the catalog's form: {malformed.Message}", malformed);
        }

        return new ShippedCatalog(files, local);
    }

    private static byte[] Resource(string name)
    {
        using Stream stream = typeof(ShippedCatalog).Assembly.GetManifestResourceStream(Prefix + name)
            ?? throw new InvalidOperationException($"The build has no catalog file {name}.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
