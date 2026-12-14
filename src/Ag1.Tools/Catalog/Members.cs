using System.Text.Json;

namespace Ag1.Tools.Catalog;

/// <summary>The per-<c>op</c> check of a tool whose one argument object serves several operations.</summary>
internal static class Members
{
    /// <summary>
    /// What is wrong with the members <paramref name="arguments"/> gives for <paramref name="op"/>: every one of
    /// <paramref name="required"/> must be there, nothing outside <paramref name="allowed"/>, and, when
    /// <paramref name="oneOf"/> is given, at least one of it. Null when nothing is wrong.
    /// </summary>
    public static string? Check(JsonElement arguments, string op, IReadOnlyList<string> required, IReadOnlyList<string> allowed, IReadOnlyList<string>? oneOf)
    {
        foreach (string member in required)
        {
            if (!arguments.TryGetProperty(member, out _))
            {
                return $"$/{member}: op {op} needs it";
            }
        }

        foreach (JsonProperty member in arguments.EnumerateObject())
        {
            if (!allowed.Contains(member.Name, StringComparer.Ordinal))
            {
                return $"$/{member.Name}: op {op} takes only {string.Join(", ", allowed)}";
            }
        }

        return oneOf is not null && !oneOf.Any(member => arguments.TryGetProperty(member, out _))
            ? $"$: op {op} changes at least one of {string.Join(", ", oneOf)}"
            : null;
    }
}
