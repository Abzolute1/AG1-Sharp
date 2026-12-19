using System.Text.RegularExpressions;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Containment;

/// <summary>
/// No test makes a container name that never ran before (2026-12-03): Windows keeps an entry for every distinct AppContainer that
/// started a process until the user signs out, and its table filled in a night of test runs that made a container per test
/// workspace. Every Host and containment fixture a test composes takes its container names from the tests' pool, and the few tests
/// that make a profile by name do so from the second, tiny pool or with a name no process runs in. This reads the sources of
/// <c>tests/</c> and <c>build/</c> and fails on any other way to a container name.
/// </summary>
public sealed partial class ContainerNameSourceTests
{
    /// <summary>The files that register a profile by name, and why that starts no new container.</summary>
    private static readonly Dictionary<string, string> ProfilesMadeByName = new(StringComparer.Ordinal)
    {
        ["tests/Ag1.Security.Windows.Tests/Profiles/ProfileTests.cs"] = "a name of the second pool, registered and deleted, no process runs in it",
        ["tests/Ag1.Security.Windows.Tests/Profiles/RegisteredOfTests.cs"] = "names of its own run, registered, looked up by SID and deleted, no process runs in them",
        ["tests/Ag1.Probe.Tests/Run/ManifestTests.cs"] = "names of the second pool, registered and deleted by the cleanup, no process runs in them",
        ["tests/Ag1.Security.Windows.Tests/Launcher/TierIdentityTests.cs"] = "the names of before, registered to be deleted by the next launch, no process runs in them",
        ["tests/Ag1.Host.Tests/Ipc/UninstallTests.cs"] = "names registered to be deleted by an uninstall, no process runs in them",
        ["tests/Ag1.Security.Windows.Tests/Grants/OldNamingUpgradeTests.cs"] = "the old names, registered to be deleted by a revoke, no process runs in them",
        ["tests/Ag1.Security.Windows.Tests/Launcher/FailClosedTests.cs"] = "a name Windows refuses, so nothing is registered",
    };

    /// <summary>The files that make container stems themselves, and why no process runs in them.</summary>
    private static readonly Dictionary<string, string> StemsMadeDirectly = new(StringComparer.Ordinal)
    {
        ["tests/Ag1.Domain.Tests/Containment/ContainmentTypesTests.cs"] = "the names' format, nothing is registered",
        ["tests/Ag1.Domain.Tests/Containment/FolderContainersTests.cs"] = "the installed Host's names, nothing is registered",
        ["tests/Ag1.Security.Windows.Tests/Profiles/AppContainerTableTests.cs"] = "a stem of all zeros, only looked up in Windows' table",
        ["tests/Ag1.LiveSmoke/SmokeGate.cs"] = "the opt-in live gate run by the owner composes the Host as installed; every test of it passes the pool",
    };

    [Fact]
    public void Every_Host_and_containment_options_a_test_composes_take_their_container_names_from_the_pool()
    {
        var unnamed = new List<string>();
        foreach ((string file, string text) in Sources())
        {
            foreach (Match composed in Composed().Matches(text))
            {
                int end = text.IndexOf(';', composed.Index);
                string statement = text[composed.Index..(end < 0 ? text.Length : end)];
                Match named = NamedContainers().Match(statement);
                if (!named.Success || !IsPooled(named.Groups["value"].Value, file))
                {
                    unnamed.Add($"{file}: {composed.Value} without the tests' container pool");
                }
            }
        }

        Assert.True(unnamed.Count == 0, string.Join("\n", unnamed));
    }

    [Fact]
    public void A_launcher_or_grant_store_a_test_makes_has_the_fixtures_pooled_options()
    {
        var unpooled = new List<string>();
        foreach ((string file, string text) in Sources())
        {
            foreach (Match made in Launchers().Matches(text))
            {
                string argument = made.Groups["options"].Value;
                bool pooled = argument is "Options" or "fixture.Options" || text.Contains($" {argument} = fixture.Options with", StringComparison.Ordinal);
                if (!pooled)
                {
                    unpooled.Add($"{file}: {made.Value}");
                }
            }
        }

        Assert.True(unpooled.Count == 0, string.Join("\n", unpooled));
    }

    [Fact]
    public void Only_the_listed_tests_register_a_profile_by_name_and_only_the_listed_ones_make_a_stem()
    {
        string[] registering = [.. Sources().Where(static source => ProfileByName().IsMatch(source.Text)).Select(static source => source.File).Order(StringComparer.Ordinal)];
        string[] stemming = [.. Sources().Where(static source => StemByHand().IsMatch(source.Text)).Select(static source => source.File).Order(StringComparer.Ordinal)];

        Assert.Equal(ProfilesMadeByName.Keys.Order(StringComparer.Ordinal), registering, StringComparer.Ordinal);
        Assert.Equal(StemsMadeDirectly.Keys.Order(StringComparer.Ordinal), stemming, StringComparer.Ordinal);
        Assert.All(ProfilesMadeByName.Values.Concat(StemsMadeDirectly.Values), static reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    [Theory]
    [InlineData("var options = new HostOptions(data, pipe, a, b, Offline: true, \"x\");", false)]
    [InlineData("var options = new HostOptions(data, pipe, a, b, Offline: true, \"x\") { Containers = containers };", true)]
    [InlineData("var options = new HostOptions(data, pipe) { Containers = new Ag1.Domain.Containment.FolderContainers(data) };", false)]
    [InlineData("Options = new ContainmentOptions(a, b, c, d) { TraverseFloor = x, Containers = Containers, };", true)]
    [InlineData("var o = new ContainmentOptions(a, b, c, d) { Containers = Ag1.Testing.Containment.NoContainers.Instance };", true)]
    public void The_check_tells_a_pooled_composition_from_one_that_would_make_new_names(string line, bool pooled)
    {
        Match composed = Composed().Match(line);
        Match named = NamedContainers().Match(line);

        Assert.True(composed.Success);
        Assert.Equal(pooled, named.Success && IsPooled(named.Groups["value"].Value, "tests/X.cs"));
    }

    private static bool IsPooled(string value, string file) =>
        value.StartsWith("PooledContainers", StringComparison.Ordinal)
        || value.StartsWith("Ag1.Testing.Containment.", StringComparison.Ordinal)
        || value is "Containers" or "containers" or "_containers"
        || (value.StartsWith("rig.Containers ?? ", StringComparison.Ordinal) && StemsMadeDirectly.ContainsKey(file));

    private static List<(string File, string Text)> Sources()
    {
        var sources = new List<(string File, string Text)>();
        foreach (string top in (string[])["tests", "build"])
        {
            foreach (string path in Directory.EnumerateFiles(Path.Combine(RepositoryPaths.Root, top), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(RepositoryPaths.Root, path).Replace('\\', '/');
                if (!relative.Contains("/bin/", StringComparison.Ordinal) && !relative.Contains("/obj/", StringComparison.Ordinal)
                    && !string.Equals(relative, "tests/Ag1.Domain.Tests/Containment/ContainerNameSourceTests.cs", StringComparison.Ordinal))
                {
                    sources.Add((relative, File.ReadAllText(path)));
                }
            }
        }

        return sources;
    }

    [GeneratedRegex(@"new\s+(?:HostOptions|ContainmentOptions)\s*\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex Composed();

    [GeneratedRegex(@"\bContainers\s*=\s*(?<value>[^,;\r\n}]+?)\s*[,;}\r\n]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex NamedContainers();

    [GeneratedRegex(@"new\s+(?:\w+\.)*(?:AppContainerLauncher|AclWorkspaceGrantStore)\s*\(\s*(?<options>[\w.]+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex Launchers();

    [GeneratedRegex(@"AppContainerProfile\.Ensure\s*\(|ContainerProfiles\.Ensure\w*\s*\(|CreateAppContainerProfile", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex ProfileByName();

    [GeneratedRegex(@"CapabilityNames\.ContainerStem\s*\(|FolderContainers\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex StemByHand();
}
