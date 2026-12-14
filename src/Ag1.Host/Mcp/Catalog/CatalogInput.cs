using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>Something the owner gives when adding an entry: a key, a token, a setting.</summary>
/// <param name="Name">Its name, which the values given are keyed by.</param>
/// <param name="Kind"><c>header</c>, <c>variable</c>, <c>argument</c> or <c>address</c>.</param>
/// <param name="Description">Its publisher's words, plain text; null for none.</param>
/// <param name="Required">Whether it must be given.</param>
/// <param name="Secret">Whether it is a key or token.</param>
/// <param name="Default">The value used when none is given; never set for a secret.</param>
/// <param name="Choices">The only values it takes; null for any.</param>
internal sealed record CatalogInput(string Name, string Kind, string? Description, bool Required, bool Secret, string? Default, IReadOnlyList<string>? Choices)
{
    /// <summary>The input as the review pane shows it.</summary>
    public McpCatalogInputBody Body() => new(Name, Kind, Required, Secret, Description, Secret ? null : Default, Choices);
}
