using System.Text;
using Ag1.Domain.Errors;
using Ag1.Mcp;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>Fills a template's <c>{name}</c> parts from what the owner gave.</summary>
internal static class CatalogTemplate
{
    /// <summary>The longest value the owner may give.</summary>
    public const int MaxValue = 4_096;

    /// <summary>
    /// <paramref name="template"/> filled from <paramref name="values"/> or the inputs' defaults; null when an input that is not
    /// required was not given.
    /// </summary>
    /// <exception cref="McpException">A required input was not given, a value is too long or holds a line break, or is not one of its choices.</exception>
    public static string? Render(string template, IReadOnlyList<CatalogInput> inputs, IReadOnlyDictionary<string, string> values, string what)
    {
        var text = new StringBuilder(template);
        foreach (CatalogInput input in inputs)
        {
            string? value = values.TryGetValue(input.Name, out string? given) && given.Length > 0 ? given : input.Secret ? null : input.Default;
            if (value is null)
            {
                if (input.Required)
                {
                    throw Invalid($"{what} needs {input.Name}; give it to add this server.");
                }

                return null;
            }

            if (value.Length > MaxValue || value.Any(char.IsControl))
            {
                throw Invalid($"The value of {input.Name} is longer than {MaxValue} characters or holds a line break.");
            }

            if (input.Choices is { Count: > 0 } choices && !choices.Contains(value, StringComparer.Ordinal))
            {
                throw Invalid($"{input.Name} is one of: {string.Join(", ", choices)}.");
            }

            text.Replace("{" + input.Name + "}", value);
        }

        return text.ToString();
    }

    private static McpException Invalid(string why) => new(ErrorCodes.McpRegistrationInvalid, why);
}
