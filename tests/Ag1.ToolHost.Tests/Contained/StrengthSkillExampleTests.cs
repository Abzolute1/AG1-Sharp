using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// The bundled skill <c>skills/strengthen-tests</c> (2026-12-11) shows the model a module, weak tests, the list of changes the real strength
/// check gives for them, and the strengthened tests. Here the real check runs over that example in a write-tier container on the stock Node:
/// the weak tests fall below the bar with exactly the list the skill shows, and the strong tests pass. If the operators or the receipt's words
/// change, this fails and the skill's example is stale.
/// </summary>
public sealed class StrengthSkillExampleTests
{
    private const string Package = """{"name":"shop","version":"1.0.0","private":true,"type":"module","scripts":{"test":"node --test test/*.test.mjs"}}""";

    [Fact]
    public async Task The_skills_weak_tests_give_the_list_it_shows_and_its_strengthened_tests_pass()
    {
        string example = Path.Combine(SkillFolder(), "example");
        string[] shown = (await File.ReadAllTextAsync(Path.Combine(example, "not-noticed.txt"), TestContext.Current.CancellationToken)).ReplaceLineEndings("\n").Split("…\n");
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await bench.WriteAsync("package.json", Package);
        await bench.WriteAsync("src/price.mjs", await ReadAsync(example, "src", "price.mjs"));
        await bench.WriteAsync("test/price.test.mjs", await ReadAsync(example, "test", "price.weak.test.mjs"));

        ToolRun weak = await bench.CheckStrengthAsync(900_000);
        await bench.WriteAsync("test/price.test.mjs", await ReadAsync(example, "test", "price.strong.test.mjs"));
        ToolRun strong = await bench.CheckStrengthAsync(900_000);

        Assert.Equal(2, shown.Length);
        Assert.Equal(1, weak.ExitCode);
        Assert.StartsWith(shown[0], weak.Text, StringComparison.Ordinal);
        Assert.Contains(shown[1], weak.Text, StringComparison.Ordinal);
        Assert.Equal(6, weak.Data<StrengthData>().Strength.Survivors.Count);
        StrengthSummary passed = strong.Data<StrengthData>().Strength;
        Assert.True((strong.Status, strong.ExitCode) == (ToolStatus.Succeeded, 0), strong.Text);
        Assert.Equal((13, 13, 13), (passed.Caught, passed.Changes, passed.Sites));
    }

    private static async Task<string> ReadAsync(string example, params string[] parts) =>
        (await File.ReadAllTextAsync(Path.Combine([example, .. parts]), TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");

    /// <summary>The skill's folder in the repository this test was built from.</summary>
    private static string SkillFolder()
    {
        for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            string candidate = Path.Combine(at.FullName, "skills", "strengthen-tests");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("skills/strengthen-tests is not above " + AppContext.BaseDirectory);
    }
}
