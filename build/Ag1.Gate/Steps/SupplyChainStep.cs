using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Ag1.Gate.Steps;

/// <summary>
/// G8 (design spec AC-1.22, §10.7): every project has a lock file, every package version is an exact pin, an
/// SBOM is produced, every GitHub action is pinned to a commit, and the third-party notices name every component.
/// </summary>
internal sealed partial class SupplyChainStep : GateStep
{
    private static readonly string[] ProjectRoots = ["src", "tests", "build"];

    public override string Id => "G8";

    public override string Title => "supply chain";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        problems.AddRange(MissingLockFiles(context.RepositoryRoot));
        problems.AddRange(InexactPins(Path.Combine(context.RepositoryRoot, "Directory.Packages.props")));
        // Every workflow (P8.4 contract 1; plan revision 127, H5): each action pinned to a commit.
        foreach (string workflow in Directory.EnumerateFiles(Path.Combine(context.RepositoryRoot, ".github", "workflows"), "*.yml").Order(StringComparer.Ordinal))
        {
            problems.AddRange(UnpinnedActions(workflow));
        }

        // The SBOM tool opens its package source even when every package is in the local package folder. Given the
        // empty offline feed it has nothing to contact; without it the tool asks nuget.org, which the gate forbids.
        string sbomDirectory = Path.Combine(context.GateDirectory, "sbom");
        string sbom = Path.Combine(sbomDirectory, "bom.json");
        CommandResult generated = await context.RunAsync(
            CommandSpec.Dotnet("sbom", "dotnet-CycloneDX", "Ag1.slnx", "-o", context.Relative(sbomDirectory), "-fn", "bom.json", "-F", "Json", "-dpr", "-ns", "-u", ChildEnvironment.OfflineFeed),
            cancellationToken).ConfigureAwait(false);
        if (generated.ExitCode != 0 || !File.Exists(sbom))
        {
            problems.Add($"the SBOM was not generated (exit {generated.ExitCode})");
        }
        else
        {
            // The notices are checked by name; the count reported is the SBOM's own, one per component entry
            // (a package of two versions is two components).
            IReadOnlyList<string> components = ComponentNames(sbom);
            string notices = await File.ReadAllTextAsync(Path.Combine(context.RepositoryRoot, "THIRD-PARTY-NOTICES.md"), cancellationToken).ConfigureAwait(false);
            problems.AddRange(components.Where(name => !notices.Contains(name, StringComparison.Ordinal)).Select(static name => $"THIRD-PARTY-NOTICES.md does not name {name}"));
            context.Measurements["sbom_components"] = ComponentCount(sbom).ToString(CultureInfo.InvariantCulture);
            context.Measurements["sbom_sha256"] = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(sbom, cancellationToken).ConfigureAwait(false)));
            if (components.Count == 0)
            {
                problems.Add("the SBOM lists no components");
            }
        }

        // Every step that can touch packages (restore, build, publish, SBOM) has run by now.
        problems.AddRange(HttpCacheEntries(context.HttpCacheDirectory).Select(file => $"a gate step fetched over HTTP: {context.Relative(file)}"));

        return problems.Count == 0
            ? StepVerdict.Pass($"lock files present, pins exact, SBOM with {context.Measurements["sbom_components"]} components, CI actions pinned, notices complete, nothing fetched over HTTP")
            : StepVerdict.Fail($"{problems.Count} problems, first: {problems[0]}");
    }

    /// <summary>Files in the gate's own NuGet HTTP cache. Each one is a response a step obtained from the network.</summary>
    public static IEnumerable<string> HttpCacheEntries(string httpCacheDirectory) =>
        Directory.Exists(httpCacheDirectory)
            ? Directory.EnumerateFiles(httpCacheDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            : [];

    /// <summary>Projects that have no <c>packages.lock.json</c> beside them.</summary>
    public static IEnumerable<string> MissingLockFiles(string repositoryRoot) =>
        ProjectRoots
            .Select(root => Path.Combine(repositoryRoot, root))
            .Where(Directory.Exists)
            .SelectMany(static directory => Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories))
            .Where(static project => !File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "packages.lock.json")))
            .Select(project => $"{Path.GetRelativePath(repositoryRoot, project)} has no packages.lock.json");

    /// <summary>Central package versions that are not exact pins of the form <c>[x.y.z]</c>.</summary>
    public static IEnumerable<string> InexactPins(string packagesProps)
    {
        XDocument document = XDocument.Load(packagesProps);
        return document.Descendants()
            .Where(static element => element.Name.LocalName is "PackageVersion" or "GlobalPackageReference")
            .Where(static element => !ExactPin().IsMatch(element.Attribute("Version")?.Value ?? string.Empty))
            .Select(static element => $"{element.Attribute("Include")?.Value} is not pinned to an exact version");
    }

    /// <summary>References outside the current checkout must name a 40-hex commit.</summary>
    public static IEnumerable<string> UnpinnedActions(string workflow)
    {
        if (!File.Exists(workflow))
        {
            return [$"{Path.GetFileName(workflow)} does not exist"];
        }

        // A reusable workflow called by its exact local path is taken from this commit.
        // The same loop checks the actions in that file too. No other local action is trusted.
        bool nativeWorkflow = File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(workflow))!, "native-desktop.yml"));
        string[] uses = [.. File.ReadAllLines(workflow).Where(static line => UsesLine().IsMatch(line))];
        return uses.Length == 0
            ? [$"{Path.GetFileName(workflow)} uses no actions; expected at least a checkout"]
            : uses.Where(line => !PinnedAction().IsMatch(line) &&
                !(nativeWorkflow && line.Trim() is "uses: ./.github/workflows/native-desktop.yml"))
                .Select(static line => $"action not pinned to a commit: {line.Trim()}");
    }

    /// <summary>How many components the SBOM lists: its <c>components</c> entries, each version of a package counted.</summary>
    public static int ComponentCount(string sbom)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(sbom));
        return document.RootElement.TryGetProperty("components", out JsonElement components) ? components.GetArrayLength() : 0;
    }

    /// <summary>The distinct names of the SBOM's components, in order, for the notices check.</summary>
    public static IReadOnlyList<string> ComponentNames(string sbom)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(sbom));
        return document.RootElement.TryGetProperty("components", out JsonElement components)
            ? [.. components.EnumerateArray().Select(static component => component.GetProperty("name").GetString()!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]
            : [];
    }

    [GeneratedRegex(@"^\[[0-9]+(?:\.[0-9]+)*(?:-[0-9A-Za-z.\-]+)?\]$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex ExactPin();

    [GeneratedRegex(@"^\s*(?:-\s*)?uses\s*:", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex UsesLine();

    [GeneratedRegex(@"uses\s*:\s*[\w./-]+@[0-9a-f]{40}(?:\s+#.*)?\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex PinnedAction();
}
