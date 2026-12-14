using Ag1.Mcp;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// A header of an address or an environment variable of a package: its name, and its value as given, as a template whose
/// <c>{name}</c> parts the owner fills in, or nothing, when the owner gives the whole value.
/// </summary>
/// <param name="Name">The header's or variable's name.</param>
/// <param name="Value">The value or its template; null when the owner gives it whole.</param>
/// <param name="Secret">Whether its value is a key or token.</param>
/// <param name="Inputs">What the owner gives for it: its template's parts, or itself; none for a fixed value.</param>
internal sealed record CatalogSetting(string Name, string? Value, bool Secret, IReadOnlyList<CatalogInput> Inputs)
{
    /// <summary>Its value from what the owner gave; null when nothing was given for an input that is not required.</summary>
    /// <exception cref="McpException">A required input was not given, or a value is not one of its choices.</exception>
    public string? Render(IReadOnlyDictionary<string, string> values) => CatalogTemplate.Render(Value ?? "{" + Name + "}", Inputs, values, Name);
}
