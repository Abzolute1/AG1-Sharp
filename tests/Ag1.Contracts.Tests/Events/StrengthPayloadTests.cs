using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// The rigorous goal's members of the contracts (2026-12-10): <c>GoalStarted.rigorous</c> and <c>VerificationRecorded.strength</c> are
/// written only when present, so every payload written before reads, and writes, byte for byte as before; the strength results' bar.
/// </summary>
public sealed class StrengthPayloadTests
{
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("x"u8);

    [Fact]
    public void A_payload_without_the_new_members_is_written_as_before_and_one_with_them_reads_back()
    {
        VerificationRecorded test = Receipt(VerifierKind.Test, null);
        VerificationRecorded strength = Receipt(VerifierKind.Strength, new StrengthResults(1, 2, 2, [new StrengthSurvivor("src/a.js", 3, "a + b", "a - b")]));

        string plain = Encoding.UTF8.GetString(EventRegistry.Encode(test));
        string measured = Encoding.UTF8.GetString(EventRegistry.Encode(strength));

        Assert.DoesNotContain("strength", plain, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"kind\":\"Strength\"", measured, StringComparison.Ordinal);
        Assert.Contains("\"strength\":{\"caught\":1,\"changes\":2,\"sites\":2,\"survivors\":[{\"after\":\"a - b\",\"before\":\"a + b\",\"line\":3,\"path\":\"src/a.js\"}]}", measured, StringComparison.Ordinal);
        Assert.Equal(strength, EventRegistry.Decode(EventTypes.VerifyRecorded, 1, EventRegistry.Encode(strength)));
        Assert.Equal(test, EventRegistry.Decode(EventTypes.VerifyRecorded, 1, EventRegistry.Encode(test)));
    }

    [Fact]
    public void A_goal_start_says_rigorous_only_when_it_is()
    {
        var started = new GoalStarted(GoalId.FromValue(1), "Fix it", [], GoalMode.Direct, false, new GoalBudgets(1, 1, 1, 1), Digest, [], Digest, Digest);

        Assert.DoesNotContain("rigorous", Encoding.UTF8.GetString(EventRegistry.Encode(started)), StringComparison.Ordinal);
        Assert.Contains(",\"rigorous\":true", Encoding.UTF8.GetString(EventRegistry.Encode(started with { Rigorous = true })), StringComparison.Ordinal);
        Assert.Equal(started with { Rigorous = true }, EventRegistry.Decode(EventTypes.GoalStarted, 1, EventRegistry.Encode(started with { Rigorous = true })));
    }

    [Theory]
    [InlineData(18, 20, 31, true)]
    [InlineData(17, 20, 31, false)]
    [InlineData(36, 40, 400, true)]
    [InlineData(35, 40, 400, false)]
    [InlineData(19, 19, 31, false)]
    [InlineData(9, 9, 9, true)]
    [InlineData(8, 9, 9, false)]
    [InlineData(9, 10, 10, true)]
    [InlineData(0, 0, 0, false)]
    public void The_bar_is_nine_in_ten_of_at_least_twenty_changes_or_of_every_site(int caught, int changes, int sites, bool meets)
    {
        var results = new StrengthResults(caught, changes, sites, [.. Enumerable.Range(1, changes - caught).Select(static line => new StrengthSurvivor("a.js", line, "a", "b"))]);

        Assert.True(results.IsWellFormed());
        Assert.Equal(meets, results.Meets());
    }

    private static VerificationRecorded Receipt(VerifierKind kind, StrengthResults? strength) =>
        new(
            VerificationId.FromValue(1), OperationId.FromValue(2), kind == VerifierKind.Strength ? "node.strength" : "node.test", kind, Digest, Digest, 0, VerificationStatus.Passed, Digest, Digest,
            ArtifactId.FromValue(3), false, [], GoalId.FromValue(4), Strength: strength);
}
