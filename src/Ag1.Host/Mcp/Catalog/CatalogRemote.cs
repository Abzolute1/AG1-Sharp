namespace Ag1.Host.Mcp.Catalog;

/// <summary>An address to reach a server at.</summary>
/// <param name="Type"><c>streamable-http</c> or <c>sse</c>.</param>
/// <param name="Url">The address, or its template.</param>
/// <param name="Headers">Its headers.</param>
/// <param name="AddressInputs">The parts of the address the owner gives.</param>
internal sealed record CatalogRemote(string Type, string Url, IReadOnlyList<CatalogSetting> Headers, IReadOnlyList<CatalogInput> AddressInputs)
{
    /// <summary>Everything the owner gives for it.</summary>
    public IReadOnlyList<CatalogInput> Inputs =>
        [.. AddressInputs.Concat(Headers.SelectMany(static header => header.Inputs)).DistinctBy(static input => input.Name, StringComparer.Ordinal)];
}
