using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Kernel.Verification;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Verification;

/// <summary>
/// Certified test results (design spec AC-4.13; plan revision 60, design notes B1, B2): read
/// from the two runs that were recorded on this machine, and refused for every output whose names and counts disagree,
/// whatever the test process printed to make them agree; only the profiles whose runner was read have a format.
/// </summary>
public sealed class ResultsReaderTests
{
    private static ResultsFormat Format(string profile) => VerifierCatalog.Profiles.Single(candidate => string.Equals(candidate.Id, profile, StringComparison.Ordinal)).Results!;

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(RepositoryPaths.Root, "fixtures", "workspaces", name)).ReplaceLineEndings("\n");

    private static string Mtp(string lines, int total, int failed, int skipped) =>
        lines + string.Create(CultureInfo.InvariantCulture, $"\nTest run summary: Failed!\n  total: {total}\n  failed: {failed}\n  succeeded: {total - failed - skipped}\n  skipped: {skipped}\n");

    [Fact]
    public void The_recorded_failures_of_the_fixture_workspaces_are_certified()
    {
        Assert.Equal(new TestResults(2, 0, ["Calc.Tests.CalculatorTests.Two_and_two_make_four"]), ResultsReader.Read(Format("dotnet"), Fixture("p4-dotnet.failure.txt")));
        Assert.Equal(new TestResults(2, 0, ["two and two make four"]), ResultsReader.Read(Format("node"), Fixture("p4-node.failure.txt")));
    }

    [Fact]
    public void Only_the_profiles_whose_runner_was_recorded_and_read_have_a_format()
    {
        Assert.Equal(
            ["dotnet", "node"],
            VerifierCatalog.Profiles.Where(static profile => profile.Results is not null).Select(static profile => profile.Id).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("a theory row and a long duration", "failed Ns.T.M(x: 1) (1m 02s 180ms)\nfailed Ns.T.N (30s 891ms)\n", 5, 2, 1, "Ns.T.M(x: 1)|Ns.T.N")]
    [InlineData("an earlier imitated count, the runner's last", "  failed: 7\n  total: 9\nfailed Ns.T.M (2ms)\n", 4, 1, 0, "Ns.T.M")]
    public void A_run_whose_names_and_counts_agree_is_certified(string why, string lines, int total, int failed, int skipped, string names)
    {
        TestResults? results = ResultsReader.Read(Format("dotnet"), Mtp(lines, total, failed, skipped));

        Assert.True(results is not null, why);
        Assert.Equal(new TestResults(total, skipped, names.Split('|')), results);
    }

    [Theory]
    [InlineData("an imitated failure line beside the runner's", "failed Ns.T.M (2ms)\nfailed Ns.T.Fake (1ms)\n", 3, 1)]
    [InlineData("a failure the runner counted but no line named", "failed Ns.T.M (2ms)\n", 3, 2)]
    [InlineData("one name failing twice", "failed Ns.T.M (2ms)\nfailed Ns.T.M (3ms)\n", 3, 2)]
    [InlineData("no failure counted", "", 3, 0)]
    public void A_dotnet_run_whose_names_and_counts_disagree_certifies_nothing(string why, string lines, int total, int failed)
    {
        Assert.True(ResultsReader.Read(Format("dotnet"), Mtp(lines, total, failed, 0)) is null, why);
    }

    [Fact]
    public void A_run_without_its_counts_or_with_too_many_names_certifies_nothing()
    {
        Assert.Null(ResultsReader.Read(Format("dotnet"), "failed Ns.T.M (2ms)\n  failed: 1\n  skipped: 0\n"));
        Assert.Null(ResultsReader.Read(Format("dotnet"), "failed Ns.T.M (2ms)\n  total: 1\n  failed: 1\n"));
        Assert.Null(ResultsReader.Read(Format("dotnet"), "1 failed\n"));
        string many = string.Concat(Enumerable.Range(0, 257).Select(static n => string.Create(CultureInfo.InvariantCulture, $"failed Ns.T.M{n} (2ms)\n")));
        Assert.Null(ResultsReader.Read(Format("dotnet"), Mtp(many, 300, 257, 0)));
        string longName = "failed Ns." + new string('T', 520) + " (2ms)\n";
        Assert.Null(ResultsReader.Read(Format("dotnet"), Mtp(longName, 3, 1, 0)));
    }

    [Fact]
    public void A_cancelled_or_todo_test_in_tap_makes_the_names_and_the_count_disagree()
    {
        const string Summary = "1..3\n# tests 3\n# suites 0\n# pass 1\n# fail 1\n# cancelled {0}\n# skipped 0\n# todo {1}\n";
        string cancelled = "not ok 1 - breaks\nnot ok 2 - is cancelled\nok 3 - works\n" + string.Format(CultureInfo.InvariantCulture, Summary, 1, 0);
        // TAP's directives are case-insensitive; written in lower case, as the repository's source scan forbids the other.
        string todo = "not ok 1 - breaks\nnot ok 2 - later # todo\nok 3 - works\n" + string.Format(CultureInfo.InvariantCulture, Summary, 0, 1);
        string plain = "not ok 1 - breaks\nok 2 - works\nok 3 - also works\n" + string.Format(CultureInfo.InvariantCulture, Summary, 0, 0);

        Assert.Null(ResultsReader.Read(Format("node"), cancelled));
        Assert.Null(ResultsReader.Read(Format("node"), todo));
        Assert.Equal(new TestResults(3, 0, ["breaks"]), ResultsReader.Read(Format("node"), plain));
    }
}
