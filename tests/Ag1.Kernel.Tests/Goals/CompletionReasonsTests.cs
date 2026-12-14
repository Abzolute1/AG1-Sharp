using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Goals;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// Contract 10's checks 3 to 6, as far as they leave a goal for the user's review (design spec P4.4 contract 10;
/// plan revision 46, T2): each reason alone, and none when everything holds. These are the reasons the journal finds
/// (schema 6, D11), so an outcome with any other set is refused there.
/// </summary>
public sealed class CompletionReasonsTests
{
    private static readonly Sha256Digest Config = Sha256Digest.Compute("config"u8);
    private static readonly Sha256Digest Revision = Sha256Digest.Compute("revision"u8);

    [Fact]
    public void Everything_as_verified_gives_no_reason()
    {
        Assert.Empty(CompleteCalls.Reasons(2, Config, allowTestChanges: false, [Receipt()], Revision, changedPaths: 0));
    }

    [Fact]
    public void Each_check_gives_its_own_reason_and_only_it()
    {
        Assert.Equal([ReviewReason.NoVerifier], CompleteCalls.Reasons(0, Config, false, [], Revision, 0));
        Assert.Equal([ReviewReason.VerifierConfigDrift], CompleteCalls.Reasons(2, Config, false, [Receipt() with { VerifierConfigDigest = Sha256Digest.Compute("other"u8) }], Revision, 0));
        Assert.Equal([ReviewReason.SourceDrift], CompleteCalls.Reasons(2, Config, false, [Receipt()], Sha256Digest.Compute("later"u8), 0));
        Assert.Equal([ReviewReason.SourceDrift], CompleteCalls.Reasons(2, Config, false, [Receipt() with { SourceRevisionBefore = Sha256Digest.Compute("before"u8) }], Revision, 0));
        Assert.Equal([ReviewReason.VerifierInputsModified], CompleteCalls.Reasons(2, Config, false, [Receipt()], Revision, 1));
    }

    [Fact]
    public void Changed_protected_paths_are_no_reason_when_tests_may_change_and_reasons_come_together_in_order()
    {
        Assert.Empty(CompleteCalls.Reasons(2, Config, allowTestChanges: true, [Receipt()], Revision, changedPaths: 3));
        Assert.Equal(
            [ReviewReason.NoVerifier, ReviewReason.VerifierConfigDrift, ReviewReason.SourceDrift, ReviewReason.VerifierInputsModified],
            CompleteCalls.Reasons(0, Config, false, [Receipt() with { VerifierConfigDigest = Revision }], Sha256Digest.Compute("later"u8), 1));
    }

    [Fact]
    public void A_cited_rigorous_receipt_that_failed_is_the_owners_to_judge_by_its_kind_and_a_failed_test_never_is()
    {
        VerificationRecorded strength = Receipt() with
        {
            VerifierId = "node.strength",
            Kind = VerifierKind.Strength,
            ExitCode = 1,
            Status = VerificationStatus.Failed,
            Strength = new StrengthResults(10, 20, 20, [.. Enumerable.Range(1, 10).Select(static line => new StrengthSurvivor("src/a.js", line, "a < b", "a >= b"))]),
        };
        VerificationRecorded review = Receipt() with { VerifierId = "review", Kind = VerifierKind.Review, ExitCode = 1, Status = VerificationStatus.Failed, Review = new ReviewResults(1, 5, 0, 1, 9, "1 finding of the review stands") };

        Assert.Equal([ReviewReason.TestStrengthBelowBar], CompleteCalls.Reasons(2, Config, false, [Receipt(), strength], Revision, 0));
        Assert.Equal([ReviewReason.ReviewFindings], CompleteCalls.Reasons(2, Config, false, [Receipt(), review], Revision, 0));
        Assert.Equal([ReviewReason.ReviewFindings, ReviewReason.TestStrengthBelowBar], CompleteCalls.Reasons(3, Config, false, [strength, review], Revision, 0).Order());
        Assert.Empty(CompleteCalls.Reasons(2, Config, false, [Receipt() with { ExitCode = 1, Status = VerificationStatus.Failed }], Revision, 0));
    }

    private static VerificationRecorded Receipt() => new(
        new VerificationId(1), new OperationId(2), "dotnet.test", VerifierKind.Test, Config, Sha256Digest.Compute("argv"u8), 0, VerificationStatus.Passed, Revision, Revision, new ArtifactId(3), Baseline: false, []);
}
