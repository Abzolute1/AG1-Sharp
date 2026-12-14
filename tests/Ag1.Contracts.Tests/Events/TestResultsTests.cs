using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// A receipt's certified results (design spec AC-4.13; plan revision 60, design notes B2, B4,
/// B5): the optional member <c>results</c> of <c>verify.recorded</c>, absent from every receipt without it so that an
/// earlier build's bytes decode as they did; what makes results well formed; and when a baseline subtracts a run.
/// </summary>
public sealed class TestResultsTests
{
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("d"u8);

    private static VerificationRecorded Receipt(TestResults? results) => new(
        new VerificationId(1), new OperationId(2), "dotnet.test", VerifierKind.Test, Digest, Digest, 2, VerificationStatus.Failed, Digest, Digest, new ArtifactId(3), false, [], new GoalId(4), results);

    [Fact]
    public void Results_travel_as_an_optional_member_and_a_receipt_without_them_has_none_in_its_bytes()
    {
        VerificationRecorded with = Receipt(new TestResults(3, 1, ["A", "B"]));
        VerificationRecorded without = Receipt(null);

        string withJson = Encoding.UTF8.GetString(EventRegistry.Encode(with));
        string withoutJson = Encoding.UTF8.GetString(EventRegistry.Encode(without));

        Assert.Contains("\"results\":{\"failedTests\":[\"A\",\"B\"],\"skipped\":1,\"total\":3}", withJson, StringComparison.Ordinal);
        Assert.DoesNotContain("results", withoutJson, StringComparison.Ordinal);
        Assert.Equal(with, EventRegistry.Decode(EventTypes.VerifyRecorded, 1, Encoding.UTF8.GetBytes(withJson)));
        Assert.Equal(without, EventRegistry.Decode(EventTypes.VerifyRecorded, 1, Encoding.UTF8.GetBytes(withoutJson)));
        Assert.NotEqual(with, without);
        Assert.NotEqual(with, Receipt(new TestResults(3, 1, ["A"])));
    }

    [Theory]
    [InlineData(3, 0, "A", true)]
    [InlineData(3, 1, "A|B", true)]
    [InlineData(3, 0, "", false)]
    [InlineData(3, 0, "B|A", false)]
    [InlineData(3, 0, "A|A", false)]
    [InlineData(2, 1, "A|B", false)]
    [InlineData(3, -1, "A", false)]
    public void Results_are_well_formed_only_with_names_in_order_once_and_counts_that_hold_them(int total, int skipped, string names, bool wellFormed)
    {
        string[] failing = names.Length == 0 ? [] : names.Split('|');

        Assert.Equal(wellFormed, new TestResults(total, skipped, failing).IsWellFormed());
    }

    [Fact]
    public void Names_are_well_formed_from_one_to_512_units_and_up_to_256_of_them()
    {
        Assert.True(new TestResults(1, 0, [new string('a', 512)]).IsWellFormed());
        Assert.False(new TestResults(1, 0, [new string('a', 513)]).IsWellFormed());
        Assert.False(new TestResults(1, 0, [string.Empty]).IsWellFormed());
        string[] many = [.. Enumerable.Range(0, 256).Select(static n => n.ToString("D3", System.Globalization.CultureInfo.InvariantCulture))];
        Assert.True(new TestResults(300, 0, many).IsWellFormed());
        Assert.False(new TestResults(300, 0, [.. many, "999"]).IsWellFormed());
    }

    [Theory]
    [InlineData(3, 0, "A", 3, 0, "A", true)]
    [InlineData(3, 0, "A|B", 3, 0, "B", true)]
    [InlineData(3, 0, "A", 3, 0, "A|B", false)]
    [InlineData(3, 0, "A", 3, 0, "B", false)]
    [InlineData(3, 0, "A", 4, 0, "A", false)]
    [InlineData(3, 0, "A", 3, 1, "A", false)]
    public void A_baseline_subtracts_a_run_with_its_counts_and_no_new_failure(int baseTotal, int baseSkipped, string baseNames, int total, int skipped, string names, bool subtracted)
    {
        var baseline = new TestResults(baseTotal, baseSkipped, baseNames.Split('|'));

        Assert.Equal(subtracted, new TestResults(total, skipped, names.Split('|')).IsSubtractedBy(baseline));
    }
}
