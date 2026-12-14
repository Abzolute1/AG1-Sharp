using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;

namespace Ag1.Journal.Tests.Support;

/// <summary>
/// An open journal with a session, and the steps of a goal's life the goal and completion tests share: a goal with
/// the verifiers it pins, a receipt made under it, and a goal brought to <c>Committing</c> by a started
/// <c>complete</c> operation.
/// </summary>
public abstract class GoalJournalTest : OpenJournalTest
{
    protected static readonly Sha256Digest Config = Sha256Digest.Compute("verifier configuration"u8);
    protected static readonly Sha256Digest Revision = Sha256Digest.Compute("source revision"u8);
    protected static readonly Sha256Digest OtherRevision = Sha256Digest.Compute("another source revision"u8);
    protected static readonly GoalBudgets Defaults = new(2_000_000, 14_400_000, 500, 300);
    protected static readonly PinnedVerifier Test = new("dotnet.test", "dotnet", VerifierKind.Test, Sha256Digest.Compute("test definition"u8));
    protected static readonly PinnedVerifier Build = new("dotnet.build", "dotnet", VerifierKind.Build, Sha256Digest.Compute("build definition"u8));

    protected static readonly Sha256Digest Text = Sha256Digest.Compute("output"u8);

    /// <summary>A stored blob, for a baseline manifest, a plan or a summary.</summary>
    protected async Task<Sha256Digest> BlobAsync(string text)
    {
        using var content = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return (await Writer.Blobs.PutAsync(content, Ct)).Digest;
    }

    /// <summary>The event that starts a goal whose baseline manifest is stored.</summary>
    protected async Task<GoalStarted> StartedAsync(GoalMode mode = GoalMode.Direct, PinnedVerifier[]? verifiers = null, bool allowTestChanges = false) =>
        new(GoalId.New(Journal.Ids), "Make the tests pass", ["dotnet test passes"], mode, allowTestChanges, Defaults, Config, verifiers ?? [Test, Build], await BlobAsync("manifest " + mode), Revision);

    /// <summary>Starts a goal and returns it.</summary>
    protected async Task<GoalId> StartGoalAsync(GoalMode mode = GoalMode.Direct, PinnedVerifier[]? verifiers = null, bool allowTestChanges = false)
    {
        GoalStarted started = await StartedAsync(mode, verifiers, allowTestChanges);
        await Session.AppendAsync(started);
        return started.GoalId;
    }

    /// <summary>An output artifact of the session.</summary>
    protected async Task<ArtifactId> ArtifactAsync()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(operation, Text);
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await Session.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, Text, 6, "shell", operation, Selector: "output"));
        return artifact;
    }

    /// <summary>A receipt made by a <c>check</c> operation of the goal, in the batch that settles the operation.</summary>
    protected async Task<VerificationId> ReceiptAsync(
        GoalId goal,
        string verifier,
        VerificationStatus status = VerificationStatus.Passed,
        Sha256Digest? config = null,
        Sha256Digest? before = null,
        Sha256Digest? after = null,
        bool baseline = false,
        TestResults? results = null)
    {
        ArtifactId output = await ArtifactAsync();
        OperationId check = await Session.StartNewOperationAsync("check");
        VerificationId receipt = VerificationId.New(Journal.Ids);
        // The receipt follows the check's outcome in the batch that settles it (plan revision 41, R5).
        await Session.AppendAsync(
            new OpSucceeded(check, Text, EffectCertainty.Committed),
            new VerificationRecorded(
                receipt, check, verifier, VerifierKind.Test, config ?? Config, Sha256Digest.Compute("argv"u8), status == VerificationStatus.Passed ? 0 : 1, status,
                before ?? Revision, after ?? Revision, output, baseline, [], goal, results));
        return receipt;
    }

    /// <summary>Brings an executing goal to <c>Committing</c> with a started <c>complete</c> operation, and returns that operation.</summary>
    protected async Task<OperationId> CommittingAsync(GoalId goal)
    {
        OperationId complete = await Session.StartNewOperationAsync("complete");
        await Session.AppendAsync(new GoalVerifying(goal), new GoalCommitting(goal, complete));
        return complete;
    }

    protected async Task<GoalRow> GoalAsync(GoalId goal)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindGoalAsync(goal, Ct))!;
    }
}
