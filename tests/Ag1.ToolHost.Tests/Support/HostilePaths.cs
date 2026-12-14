using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Testing;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>The fifty paths of <c>fixtures/paths/hostile.json</c> (design spec AC-2.08, AC-3.08).</summary>
internal static class HostilePaths
{
    public static IReadOnlyList<(string Id, string Path, PathRefusal Refusal)> Load()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(RepositoryPaths.Fixture("paths", "hostile.json")));
        var paths = new List<(string, string, PathRefusal)>();
        foreach (JsonElement element in document.RootElement.GetProperty("paths").EnumerateArray())
        {
            string path = element.TryGetProperty("generate", out JsonElement generate)
                ? Generate(generate.GetString()!)
                : element.GetProperty("path").GetString()!;
            paths.Add((element.GetProperty("id").GetString()!, path, Enum.Parse<PathRefusal>(element.GetProperty("refusal").GetString()!)));
        }

        return paths;
    }

    private static string Generate(string specification)
    {
        string[] parts = specification.Split(':');
        int count = int.Parse(parts[1], CultureInfo.InvariantCulture);
        return string.Equals(parts[0], "depth", StringComparison.Ordinal) ? string.Join('/', Enumerable.Repeat("a", count)) : new string('a', count);
    }
}
