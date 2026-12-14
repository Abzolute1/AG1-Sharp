using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>Continuation wording must distinguish a failed current receipt from a verifier that has not run yet.</summary>
public sealed class GoalDriverPromptTests
{
    private static readonly Sha256Digest Config = Sha256Digest.Compute("config"u8);
    private static readonly Sha256Digest Revision = Sha256Digest.Compute("revision"u8);

    [Fact]
    public void A_current_failed_verifier_tells_the_model_not_to_blindly_retry_it()
    {
        var goal = new GoalRecord(new GoalStarted(
            new GoalId(1),
            "Build the application",
            [],
            GoalMode.Direct,
            AllowTestChanges: false,
            GoalBudgets.Unlimited,
            Config,
            [new PinnedVerifier("node.build", "node", VerifierKind.Build, Config)],
            Revision,
            Revision));
        var operation = new OperationId(2);
        goal.OperationStarted(operation, "check");
        goal.Receipt(new VerificationRecorded(
            new VerificationId(3),
            operation,
            "node.build",
            VerifierKind.Build,
            Config,
            Sha256Digest.Compute("argv"u8),
            1,
            VerificationStatus.Failed,
            Revision,
            Revision,
            new ArtifactId(4),
            Baseline: false,
            [],
            goal.Id));

        string prompt = GoalDriver.Prompt(goal, elapsedMs: 0);

        Assert.Contains("Current verifier failure with no subsequent workspace change: node.build.", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not rerun an unchanged failed verifier or call complete with its failed receipt.", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not spend another goal turn deleting temporary output", prompt, StringComparison.Ordinal);
    }
}
