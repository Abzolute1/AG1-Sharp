using Ag1.Mcp;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>An argument of a package: positional or named (<c>--flag</c>), its value as given or as a template.</summary>
/// <param name="Named">Whether it is named.</param>
/// <param name="Name">A named argument's flag, such as <c>--context</c>; null for a positional one.</param>
/// <param name="Value">Its value or template; null when the owner gives it.</param>
/// <param name="Inputs">What the owner gives for it; none for a fixed value.</param>
internal sealed record CatalogArgument(bool Named, string? Name, string? Value, IReadOnlyList<CatalogInput> Inputs)
{
    /// <summary>The words it adds to the command line: none when its value is optional and was not given.</summary>
    /// <exception cref="McpException">A required input was not given.</exception>
    public IEnumerable<string> Render(IReadOnlyDictionary<string, string> values)
    {
        string? value = Inputs.Count == 0 ? Value : CatalogTemplate.Render(Value ?? "{" + Inputs[0].Name + "}", Inputs, values, Name ?? Inputs[0].Name);
        if (Inputs.Count > 0 && value is null)
        {
            return [];
        }

        if (Named && Name is not null)
        {
            return value is null ? [Name] : [Name, value];
        }

        return value is null ? [] : [value];
    }
}
