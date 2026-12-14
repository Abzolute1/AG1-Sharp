using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>goals</c> projection (design spec P4.4 contract 1, §7.3.5 goal phase, schema 6).</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="SessionId">The session that pursues it.</param>
/// <param name="Phase">Where it stands in the phase machine.</param>
/// <param name="Mode">Whether it was planned first.</param>
/// <param name="Objective">What it is to achieve.</param>
/// <param name="Criteria">Its acceptance criteria, as their canonical JSON array.</param>
/// <param name="AllowTestChanges">Whether it may change what a verifier reads.</param>
/// <param name="Budgets">The limits of its budget.</param>
/// <param name="VerifierConfigDigest">The verifier configuration pinned at its start.</param>
/// <param name="Verifiers">The verifiers pinned at its start, as their canonical JSON array.</param>
/// <param name="BaselineManifest">The blob of path → digest of every protected path at its start.</param>
/// <param name="SourceRevision">The source revision at its start.</param>
/// <param name="StartedUtc">The stamped time of its start, from which its wall clock runs.</param>
/// <param name="StallReason">Why it stalled, while it is stalled.</param>
/// <param name="StallTriple">The last stall triple a turn of it ended with.</param>
/// <param name="StallCount">How many turns in a row ended with that triple.</param>
/// <param name="GuardBlocks">How many calls the repetition guard has blocked in it.</param>
/// <param name="StartedSeq">The sequence number of its <c>goal.started</c>.</param>
/// <param name="OutcomeSeq">The sequence number of the event that made it terminal.</param>
/// <param name="LastSeq">The sequence number of its last event.</param>
public sealed record GoalRow(
    GoalId GoalId,
    SessionId SessionId,
    GoalPhase Phase,
    GoalMode Mode,
    string Objective,
    string Criteria,
    bool AllowTestChanges,
    GoalBudgets Budgets,
    Sha256Digest VerifierConfigDigest,
    string Verifiers,
    Sha256Digest BaselineManifest,
    Sha256Digest SourceRevision,
    DateTimeOffset StartedUtc,
    StallReason? StallReason,
    Sha256Digest? StallTriple,
    int StallCount,
    int GuardBlocks,
    Seq StartedSeq,
    Seq? OutcomeSeq,
    Seq LastSeq);
