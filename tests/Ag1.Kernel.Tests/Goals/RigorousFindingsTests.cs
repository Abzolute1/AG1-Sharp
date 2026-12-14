using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Goals;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// What the owner is shown under a rigorous check that did not pass (2026-12-10): a strength check's changes that the tests did not notice,
/// from its receipt; a review's reason and the findings of its stored verdict; nothing for a pass; and never more than its limit.
/// </summary>
public sealed class RigorousFindingsTests
{
    [Fact]
    public void A_failed_strength_check_shows_what_its_tests_did_not_notice()
    {
        VerificationRecorded strength = Receipt(VerifierKind.Strength) with
        {
            Strength = new StrengthResults(18, 20, 31, [new StrengthSurvivor("src/a.js", 4, "  return a + b;", "  return a - b;"), new StrengthSurvivor("src/b.js", 9, "x < y", "x <= y")]),
        };

        Assert.Equal(
            "  the tests caught 18 of 20 changes; not noticed:\n  src/a.js:4: return a + b;  ->  return a - b;\n  src/b.js:9: x < y  ->  x <= y",
            RigorousFindings.Of(strength, []));
    }

    [Fact]
    public void A_failed_review_shows_its_reason_and_each_finding_and_a_pass_shows_nothing()
    {
        VerificationRecorded review = Receipt(VerifierKind.Review) with { Review = new ReviewResults(1, 3, 0, 1, 8, "1 finding of the review stands") };
        byte[] verdict = """
            {"outcome":"failed","findings":[{"requirement":"shout('Ada') returns HELLO, ADA!","requirementAt":"goal","evidence":"hello, ada!","evidenceAt":"command","difference":"shout lowers the case."}],"checked":[]}
            """u8.ToArray();

        Assert.Equal(
            "  1 finding of the review stands\n  1. shout('Ada') returns HELLO, ADA! (goal)\n     found: hello, ada! (command)\n     differs: shout lowers the case.",
            RigorousFindings.Of(review, verdict));
        Assert.Equal("  1 finding of the review stands\n  (the stored verdict could not be read)", RigorousFindings.Of(review, "{not json"u8));
        Assert.Empty(RigorousFindings.Of(review with { Status = VerificationStatus.Passed, ExitCode = 0, Review = new ReviewResults(0, 5, 0, 1, 8) }, verdict));
    }

    [Fact]
    public void Many_findings_are_cut_to_the_limit()
    {
        VerificationRecorded strength = Receipt(VerifierKind.Strength) with
        {
            Strength = new StrengthResults(0, 40, 40, [.. Enumerable.Range(1, 40).Select(static line => new StrengthSurvivor("src/a.js", line, new string('a', 200), new string('b', 200)))]),
        };

        string shown = RigorousFindings.Of(strength, []);

        Assert.Equal(RigorousFindings.MostUnits, shown.Length);
        Assert.EndsWith("...", shown, StringComparison.Ordinal);
    }

    private static VerificationRecorded Receipt(VerifierKind kind) => new(
        new VerificationId(1), new OperationId(2), kind == VerifierKind.Review ? "review" : "node.strength", kind, Sha256Digest.Compute("c"u8), Sha256Digest.Compute("a"u8), 1,
        VerificationStatus.Failed, Sha256Digest.Compute("r"u8), Sha256Digest.Compute("r"u8), new ArtifactId(3), Baseline: false, []);
}
