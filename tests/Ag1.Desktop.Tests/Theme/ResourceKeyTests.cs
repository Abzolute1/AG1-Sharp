using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// Every resource the desktop names by key, in XAML (<c>{StaticResource Ag1…}</c>) or in code (<c>Style("Ag1…")</c>,
/// <c>Brush("Ag1…")</c>, <c>Resources["Ag1…"]</c>), is defined by one of its theme dictionaries: a key that is not would only fail when
/// the view that names it is first shown, which no test of this project sees.
/// </summary>
public sealed partial class ResourceKeyTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Every_key_the_desktop_names_is_defined_by_a_theme_dictionary()
    {
        string root = RepositoryPaths.Source("Ag1.Desktop");
        string[] files = [.. Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(static path => (path.EndsWith(".xaml", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];

        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in files.Where(static path => path.EndsWith(".xaml", StringComparison.Ordinal)))
        {
            foreach (XElement element in XDocument.Load(file).Descendants())
            {
                if ((string?)element.Attribute(Xaml + "Key") is { } key)
                {
                    defined.Add(key);
                }
            }
        }

        // Keys a view adds to the resources in code at start (the appearance's own), by their literal definition.
        foreach (string file in files.Where(static path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            foreach (Match match in Defined().Matches(File.ReadAllText(file)))
            {
                defined.Add(match.Groups["key"].Value);
            }
        }

        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (Match match in Named().Matches(text))
            {
                string key = match.Groups["key"].Value;
                if (!defined.Contains(key))
                {
                    missing.Add(Path.GetFileName(file) + ": " + key);
                }
            }
        }

        Assert.Empty(missing);
    }

    [GeneratedRegex("(?:StaticResource |ThemeResource |Style\\(\"|Brush\\(\"|Font\\(\"|Text\\(\"|Resources\\[\")(?<key>Ag1[A-Za-z0-9]+)", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Named();

    [GeneratedRegex("Resources\\[\"(?<key>Ag1[A-Za-z0-9]+)\"\\] = ", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Defined();
}
