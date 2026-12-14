using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// One populated instance of every event payload of journal schema 6 (plan revision 35), with its expected
/// canonical JSON written by hand: members in ordinal order, absent rather than null, lists as they are.
/// </summary>
internal static class SchemaSixSamples
{
    private const string D1 = "sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";
    private const string D2 = "sha256:d4735e3a265e16eee03f59718b9b5d03019c07d8b6c51f90da3a666eec13ab35";
    private const string Hex1 = "6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";

    private static readonly Sha256Digest Digest1 = Sha256Digest.Compute("1"u8);
    private static readonly Sha256Digest Digest2 = Sha256Digest.Compute("2"u8);
    private static readonly OperationId Operation = new(1);
    private static readonly TurnId Turn = new(5);
    private static readonly ArtifactId Artifact = new(6);
    private static readonly GoalId Goal = new(10);
    private static readonly PlanId Plan = new(11);
    private static readonly VerificationId Receipt = new(12);
    private static readonly TaskEntryId Entry = new(13);
    private static readonly TodoItemId Todo = new(15);
    private static readonly EpisodeId Episode = new(18);
    private static readonly SubagentId Subagent = new(19);
    private static readonly JobId Job = new(21);
    private static readonly ReservationId Reservation = new(22);
    private static readonly CompactionId Compaction = new(23);

    private static readonly string Op = Text("opn", 1);
    private static readonly string Trn = Text("trn", 5);
    private static readonly string Art = Text("art", 6);
    private static readonly string Gol = Text("gol", 10);
    private static readonly string Pln = Text("pln", 11);
    private static readonly string Vrf = Text("vrf", 12);
    private static readonly string Ent = Text("ent", 13);
    private static readonly string Tdo = Text("tdo", 15);
    private static readonly string Epi = Text("epi", 18);
    private static readonly string Sub = Text("sub", 19);
    private static readonly string Job21 = Text("job", 21);
    private static readonly string Rsv = Text("rsv", 22);
    private static readonly string Cpt = Text("cpt", 23);

    public static IReadOnlyList<(string Type, EventPayload Payload, string Json)> All { get; } =
    [
        (EventTypes.GoalStarted,
            new GoalStarted(Goal, "Ship it", ["builds", "tests pass"], GoalMode.Direct, AllowTestChanges: false, new GoalBudgets(2_000_000, 14_400_000, 500, 300), Digest1,
                [new PinnedVerifier("dotnet.test", "dotnet", VerifierKind.Test, Digest2)], Digest2, Digest1),
            "{\"allowTestChanges\":false,\"baselineManifest\":\"" + D2 + "\",\"budgets\":{\"modelRequests\":300,\"tokens\":2000000,\"toolCalls\":500,\"wallClockMs\":14400000},"
            + "\"criteria\":[\"builds\",\"tests pass\"],\"goalId\":\"" + Gol + "\",\"mode\":\"Direct\",\"objective\":\"Ship it\",\"sourceRevision\":\"" + D1 + "\","
            + "\"verifierConfigDigest\":\"" + D1 + "\",\"verifiers\":[{\"definitionDigest\":\"" + D2 + "\",\"kind\":\"Test\",\"profile\":\"dotnet\",\"verifierId\":\"dotnet.test\"}]}"),
        (EventTypes.GoalPlanSubmitted, new GoalPlanSubmitted(Goal, Plan, Operation, Digest1),
            "{\"goalId\":\"" + Gol + "\",\"operationId\":\"" + Op + "\",\"planDigest\":\"" + D1 + "\",\"planId\":\"" + Pln + "\"}"),
        (EventTypes.PlanAccepted, new PlanAccepted(Goal, Plan), "{\"goalId\":\"" + Gol + "\",\"planId\":\"" + Pln + "\"}"),
        (EventTypes.PlanRejected, new PlanRejected(Goal, Plan, "too broad"), "{\"goalId\":\"" + Gol + "\",\"planId\":\"" + Pln + "\",\"reason\":\"too broad\"}"),
        (EventTypes.GoalVerifying, new GoalVerifying(Goal), "{\"goalId\":\"" + Gol + "\"}"),
        (EventTypes.GoalExecuting, new GoalExecuting(Goal), "{\"goalId\":\"" + Gol + "\"}"),
        (EventTypes.GoalCommitting, new GoalCommitting(Goal, Operation), "{\"goalId\":\"" + Gol + "\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.GoalCompleted, new GoalCompleted(Goal, Digest1, [Receipt], Digest2, []),
            "{\"baselineFailures\":[],\"goalId\":\"" + Gol + "\",\"receipts\":[\"" + Vrf + "\"],\"sourceRevision\":\"" + D1 + "\",\"verifierConfigDigest\":\"" + D2 + "\"}"),
        (EventTypes.GoalReviewRequired, new GoalReviewRequired(Goal, [ReviewReason.SourceDrift], [Receipt], Digest1, ["tests/a.cs"], Digest2),
            "{\"changedPaths\":[\"tests/a.cs\"],\"goalId\":\"" + Gol + "\",\"reasons\":[\"SourceDrift\"],\"receipts\":[\"" + Vrf + "\"],\"sourceRevision\":\"" + D1 + "\",\"summary\":\"" + D2 + "\"}"),
        (EventTypes.GoalCommitRejected, new GoalCommitRejected(Goal, CommitRejection.VerifierUnmet), "{\"goalId\":\"" + Gol + "\",\"reason\":\"VerifierUnmet\"}"),
        (EventTypes.GoalStalled, new GoalStalled(Goal, StallReason.NoProgress), "{\"goalId\":\"" + Gol + "\",\"reason\":\"NoProgress\"}"),
        (EventTypes.GoalResumed, new GoalResumed(Goal), "{\"goalId\":\"" + Gol + "\"}"),
        (EventTypes.GoalPaused, new GoalPaused(Goal), "{\"goalId\":\"" + Gol + "\"}"),
        (EventTypes.OfferMade, new OfferMade(Turn, "Install it now?", "The update fixes the crash on start.", ["Install now", "Wait for 2.1"]),
            "{\"choices\":[\"Install now\",\"Wait for 2.1\"],\"explanation\":\"The update fixes the crash on start.\",\"question\":\"Install it now?\",\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.OfferAnswered, new OfferAnswered(Turn, new TurnId(7), 1), "{\"choice\":1,\"offerTurnId\":\"" + Trn + "\",\"turnId\":\"" + Text("trn", 7) + "\"}"),
        (EventTypes.GoalReviewAccepted, new GoalReviewAccepted(Goal), "{\"goalId\":\"" + Gol + "\"}"),
        (EventTypes.GoalReviewReturned, new GoalReviewReturned(Goal), "{\"goalId\":\"" + Gol + "\"}"),
        (EventTypes.PlanDrafted, new PlanDrafted(Goal, "{}"), "{\"goalId\":\"" + Gol + "\",\"plan\":\"{}\"}"),
        (EventTypes.PlanRevised, new PlanRevised(Goal, Plan, 2, "{}", "S1 split"),
            "{\"goalId\":\"" + Gol + "\",\"plan\":\"{}\",\"planId\":\"" + Pln + "\",\"reason\":\"S1 split\",\"version\":2}"),
        (EventTypes.PlanStepChecked, new PlanStepChecked(Goal, Plan, "S1", Operation, true, [new StepProduct("a.js", Hex1), new StepProduct("b.js")]),
            "{\"goalId\":\"" + Gol + "\",\"operationId\":\"" + Op + "\",\"passed\":true,\"planId\":\"" + Pln + "\",\"products\":[{\"path\":\"a.js\",\"sha256\":\"" + Hex1 + "\"},{\"path\":\"b.js\"}],\"step\":\"S1\"}"),
        (EventTypes.GoalAbandoned, new GoalAbandoned(Goal, "stopped by the user"), "{\"goalId\":\"" + Gol + "\",\"reason\":\"stopped by the user\"}"),
        (EventTypes.TaskAdded, new TaskAdded(Entry, TaskEntryKind.Fact, "The build uses .NET 10.", ["file:global.json@sha256:" + Hex1], Confidence.High, "read it"),
            "{\"confidence\":\"High\",\"entryId\":\"" + Ent + "\",\"kind\":\"Fact\",\"reason\":\"read it\",\"sources\":[\"file:global.json@sha256:" + Hex1 + "\"],\"statement\":\"The build uses .NET 10.\"}"),
        (EventTypes.TaskUpdated, new TaskUpdated(Entry, Statement: "Changed.", Sources: ["artifact:" + Art]),
            "{\"entryId\":\"" + Ent + "\",\"sources\":[\"artifact:" + Art + "\"],\"statement\":\"Changed.\"}"),
        (EventTypes.TaskResolved, new TaskResolved(Entry), "{\"entryId\":\"" + Ent + "\"}"),
        (EventTypes.TaskSuperseded, new TaskSuperseded(Entry, new TaskEntryId(14)), "{\"by\":\"" + Text("ent", 14) + "\",\"entryId\":\"" + Ent + "\"}"),
        (EventTypes.TaskFocusSet, new TaskFocusSet(Objective: "Fix it", NextAction: "run the tests", BlockerId: Entry),
            "{\"blockerId\":\"" + Ent + "\",\"nextAction\":\"run the tests\",\"objective\":\"Fix it\"}"),
        (EventTypes.TodoAdded, new TodoAdded(Todo, "Write the test", 1), "{\"itemId\":\"" + Tdo + "\",\"position\":1,\"text\":\"Write the test\"}"),
        (EventTypes.TodoUpdated, new TodoUpdated(Todo, Status: TodoStatus.Done), "{\"itemId\":\"" + Tdo + "\",\"status\":\"Done\"}"),
        (EventTypes.MemoryWritten, new MemoryWritten(MemoryScope.Workspace, 2, Digest2, 3, [new MemoryId(16)], [], [new MemoryId(17)], new WorkspaceId(9), Digest1, Operation),
            "{\"activeEntries\":3,\"added\":[\"" + Text("mem", 16) + "\"],\"archived\":[\"" + Text("mem", 17) + "\"],\"digest\":\"" + D2 + "\",\"operationId\":\"" + Op + "\",\"previousDigest\":\"" + D1 + "\","
            + "\"scope\":\"Workspace\",\"updated\":[],\"version\":2,\"workspaceId\":\"" + Text("wsp", 9) + "\"}"),
        (EventTypes.EpisodeOpened, new EpisodeOpened(Episode, "Fix the parser"), "{\"episodeId\":\"" + Epi + "\",\"title\":\"Fix the parser\"}"),
        (EventTypes.EpisodeClosed, new EpisodeClosed(Episode, EpisodeOutcome.Completed, [new EpisodeClaim(TaskEntryKind.Result, "Parser fixed.", ["verify:" + Vrf], Confidence.High)], 40, 55),
            "{\"claims\":[{\"confidence\":\"High\",\"kind\":\"Result\",\"sources\":[\"verify:" + Vrf + "\"],\"statement\":\"Parser fixed.\"}],\"episodeId\":\"" + Epi + "\","
            + "\"firstSeq\":40,\"lastSeq\":55,\"outcome\":\"Completed\"}"),
        (EventTypes.LeaseGranted, new LeaseGranted(Artifact, 120), "{\"artifactId\":\"" + Art + "\",\"minutes\":120}"),
        (EventTypes.LeaseReleased, new LeaseReleased(Artifact, LeaseRelease.Receipt), "{\"artifactId\":\"" + Art + "\",\"reason\":\"Receipt\"}"),
        (EventTypes.SubagentSpawned, new SubagentSpawned(Subagent, Operation, SubagentProfile.Explore, new SessionId(20), new SubagentLimits(12, 300_000, 200_000)),
            "{\"childSessionId\":\"" + Text("ses", 20) + "\",\"limits\":{\"tokens\":200000,\"turns\":12,\"wallClockMs\":300000},\"operationId\":\"" + Op + "\",\"profile\":\"Explore\",\"subagentId\":\"" + Sub + "\"}"),
        (EventTypes.SubagentRunning, new SubagentRunning(Subagent, 1), "{\"run\":1,\"subagentId\":\"" + Sub + "\"}"),
        (EventTypes.SubagentCheckpointed, new SubagentCheckpointed(Subagent, 3, "Found the entry point.", ["file:src/a.cs@sha256:" + Hex1]),
            "{\"evidenceRefs\":[\"file:src/a.cs@sha256:" + Hex1 + "\"],\"subagentId\":\"" + Sub + "\",\"summary\":\"Found the entry point.\",\"turn\":3}"),
        (EventTypes.SubagentCompleted, new SubagentCompleted(Subagent, Artifact, "Done."), "{\"resultArtifact\":\"" + Art + "\",\"subagentId\":\"" + Sub + "\",\"summary\":\"Done.\"}"),
        (EventTypes.SubagentFailed, new SubagentFailed(Subagent, "AG1-SUB-001"), "{\"reason\":\"AG1-SUB-001\",\"subagentId\":\"" + Sub + "\"}"),
        (EventTypes.SubagentCancelled, new SubagentCancelled(Subagent), "{\"subagentId\":\"" + Sub + "\"}"),
        (EventTypes.SubagentSuspended, new SubagentSuspended(Subagent), "{\"subagentId\":\"" + Sub + "\"}"),
        (EventTypes.JobIntent, new JobIntent(Job, Operation, Digest1), "{\"commandDigest\":\"" + D1 + "\",\"jobId\":\"" + Job21 + "\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.JobRunning, new JobRunning(Job, 4242), "{\"jobId\":\"" + Job21 + "\",\"pid\":4242}"),
        (EventTypes.JobExited, new JobExited(Job, 0, Artifact), "{\"exitCode\":0,\"jobId\":\"" + Job21 + "\",\"outputArtifact\":\"" + Art + "\"}"),
        (EventTypes.JobUnknown, new JobUnknown(Job), "{\"jobId\":\"" + Job21 + "\"}"),
        (EventTypes.VerifyRecorded,
            new VerificationRecorded(Receipt, Operation, "dotnet.test", VerifierKind.Test, Digest1, Digest2, 0, VerificationStatus.Passed, Digest1, Digest1, Artifact, Baseline: false, [Artifact], Goal),
            "{\"argvDigest\":\"" + D2 + "\",\"baseline\":false,\"exitCode\":0,\"goalId\":\"" + Gol + "\",\"kind\":\"Test\",\"operationId\":\"" + Op + "\",\"outputArtifact\":\"" + Art + "\","
            + "\"receiptId\":\"" + Vrf + "\",\"releasedLeases\":[\"" + Art + "\"],\"sourceRevisionAfter\":\"" + D1 + "\",\"sourceRevisionBefore\":\"" + D1 + "\",\"status\":\"Passed\","
            + "\"verifierConfigDigest\":\"" + D1 + "\",\"verifierId\":\"dotnet.test\"}"),
        (EventTypes.BudgetReserved, new BudgetReserved(Reservation, Goal, BudgetClass.Normal, BudgetKind.ModelRequest, 12_048, TurnId: Turn, EstimatedInput: 6_000, MaximumOutput: 4_000, Margin: 2_048),
            "{\"class\":\"Normal\",\"estimatedInput\":6000,\"goalId\":\"" + Gol + "\",\"kind\":\"ModelRequest\",\"margin\":2048,\"maximumOutput\":4000,\"reservationId\":\"" + Rsv + "\","
            + "\"tokens\":12048,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.BudgetSettled, new BudgetSettled(Reservation, 9_000), "{\"reservationId\":\"" + Rsv + "\",\"tokens\":9000}"),
        (EventTypes.BudgetUnresolved, new BudgetUnresolved(Reservation), "{\"reservationId\":\"" + Rsv + "\"}"),
        (EventTypes.BudgetReviewed, new BudgetReviewed([Reservation]), "{\"reservationIds\":[\"" + Rsv + "\"]}"),
        (EventTypes.CompactionReserved, new CompactionReserved(Compaction, 41, new PolicyRevision(Digest1), "local-qwen", Digest2),
            "{\"compactionId\":\"" + Cpt + "\",\"policyRevision\":\"" + D1 + "\",\"profileId\":\"local-qwen\",\"promptDigest\":\"" + D2 + "\",\"streamVersion\":41}"),
        (EventTypes.CompactionActivated, new CompactionActivated(Compaction, Artifact, 30, 31),
            "{\"compactionId\":\"" + Cpt + "\",\"cutSeq\":30,\"keptFromSeq\":31,\"summaryRef\":\"" + Art + "\"}"),
        (EventTypes.CompactionAbandoned, new CompactionAbandoned(Compaction, "policy changed"), "{\"compactionId\":\"" + Cpt + "\",\"reason\":\"policy changed\"}"),
        (EventTypes.GuardObserved, new GuardObserved("read", Digest1, Digest2, Digest1),
            "{\"argsDigest\":\"" + D1 + "\",\"resultDigest\":\"" + D2 + "\",\"targetRevision\":\"" + D1 + "\",\"tool\":\"read\"}"),
        (EventTypes.GuardBlocked, new GuardBlocked("read", Digest1, Digest1), "{\"argsDigest\":\"" + D1 + "\",\"targetRevision\":\"" + D1 + "\",\"tool\":\"read\"}"),
        (EventTypes.GuardCleared, new GuardCleared(Digest1), "{\"targetRevision\":\"" + D1 + "\"}"),
        (EventTypes.UndoCompleted, new UndoCompleted(Operation, Digest1, Digest2), "{\"afterDigest\":\"" + D2 + "\",\"beforeDigest\":\"" + D1 + "\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.UndoNotApplied, new UndoNotApplied(Operation, "AG1-UND-001"), "{\"operationId\":\"" + Op + "\",\"reason\":\"AG1-UND-001\"}"),
    ];

    private static string Text(string prefix, int value) => prefix + "_" + value.ToString("x32", CultureInfo.InvariantCulture);
}
