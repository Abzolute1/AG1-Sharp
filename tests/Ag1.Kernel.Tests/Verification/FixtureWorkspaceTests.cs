using System.Text.Json;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Verification;
using Ag1.Testing;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Verification;

/// <summary>
/// The fixture workspaces <c>p4-dotnet</c> and <c>p4-node</c> (design spec P4.5, AC-4.08; plan revision 56, D1):
/// contract 8's detection marks each one's profile, binds its commands and protects its tests and nothing else; and
/// the <c>check</c> extractor keeps the failing test of each one's recorded failure.
/// </summary>
public sealed class FixtureWorkspaceTests
{
    public static TheoryData<string, string, string[], string[]> Workspaces => new()
    {
        { "p4-dotnet", "dotnet", ["build", "--nologo", "-v", "q", "-m:1"], ["build", "--nologo", "-v", "q", "-m:1", "-p:Ag1RunTestApplications=true"] },
        { "p4-node", "node", ["run", "typecheck", "--silent"], ["test", "--silent"] },
    };

    [Theory]
    [MemberData(nameof(Workspaces))]
    public void Detection_marks_the_profile_binds_its_commands_and_protects_the_tests_and_nothing_else(string workspace, string profile, string[] build, string[] test)
    {
        string root = RepositoryPaths.Fixture("workspaces", workspace);
        string[] files = [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))];

        VerifierSet set = VerifierSet.Resolve(Detect(root), Environment("dotnet.exe", "npm.cmd"));

        VerifierDefinition[] found = [.. set.Definitions.OrderBy(static definition => definition.Kind, StringComparer.Ordinal)];
        Assert.All(found, definition => Assert.Equal(profile, definition.Id));
        Assert.Equal(["build", "test"], found.Select(static definition => definition.Kind), StringComparer.Ordinal);
        Assert.Equal(build, found[0].Arguments);
        Assert.Equal(test, found[1].Arguments);

        // Every test file is protected, and no source file is.
        PathGlob[] globs = [.. found[1].ProtectedGlobs.Select(static glob => PathGlob.TryParse(glob, out PathGlob? one, out _) ? one! : throw new InvalidOperationException(glob))];
        string[] protectedFiles = [.. files.Where(file => globs.Any(glob => glob.Matches(file)))];
        Assert.Contains(protectedFiles, static file => file.Contains("test", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".json", StringComparison.Ordinal));
        Assert.DoesNotContain(protectedFiles, static file => file.StartsWith("src/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("p4-dotnet", "failed Calc.Tests.CalculatorTests.Two_and_two_make_four (2ms)")]
    [InlineData("p4-node", "not ok 2 - two and two make four")]
    public void The_check_extractor_keeps_the_failing_test_of_the_recorded_failure(string workspace, string failing)
    {
        string output = File.ReadAllText(RepositoryPaths.Fixture("workspaces", workspace + ".failure.txt"));
        string result = "receipt vrf_1: failed; " + workspace + ".test, exit code 1\nexit code: 1\noutput: 900 bytes, sha256 00; the end of it:\n" + output;

        IReadOnlyList<string> kept = SalientLines.For("check", result);

        Assert.Equal(["receipt vrf_1: failed; " + workspace + ".test, exit code 1", failing], kept.Take(2), StringComparer.Ordinal);
    }

    /// <summary>What the tool host's <c>detect</c> finds at the root: its files' names, and the script names of its <c>package.json</c>.</summary>
    private static JsonElement Detect(string root)
    {
        string[] markers = [.. Directory.EnumerateFiles(root).Select(static file => Path.GetFileName(file))];
        string package = Path.Combine(root, "package.json");
        string[] scripts = File.Exists(package)
            ? [.. JsonDocument.Parse(File.ReadAllText(package)).RootElement.GetProperty("scripts").EnumerateObject().Select(static script => script.Name)]
            : [];
        static string List(IEnumerable<string> names) => "[" + string.Join(',', names.Select(static name => "\"" + name + "\"")) + "]";
        using JsonDocument detected = JsonDocument.Parse("{\"markers\":" + List(markers) + ",\"scripts\":" + List(scripts) + ",\"cmakeDirectories\":[]}");
        return detected.RootElement.Clone();
    }
}
