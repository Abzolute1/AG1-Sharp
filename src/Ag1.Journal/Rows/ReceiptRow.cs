using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>verification_receipts</c> projection: one <c>VerificationReceipt</c> (P4.4 contract 8, schema 6).</summary>
/// <param name="ReceiptId">The receipt.</param>
/// <param name="SessionId">The session whose <c>check</c> made it.</param>
/// <param name="GoalId">The goal it ran under, when there was one.</param>
/// <param name="OperationId">The <c>check</c> operation.</param>
/// <param name="VerifierId">The verifier.</param>
/// <param name="Kind">Build, test, strength or review.</param>
/// <param name="VerifierConfigDigest">The verifier configuration it ran under.</param>
/// <param name="ArgvDigest">The digest of its argument vector.</param>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Status">What the run showed.</param>
/// <param name="SourceRevisionBefore">The <c>content</c> source revision before.</param>
/// <param name="SourceRevisionAfter">The same after.</param>
/// <param name="OutputArtifact">The run's output.</param>
/// <param name="Baseline">Whether it ran before the goal's first change of the workspace.</param>
/// <param name="RecordedSeq">The sequence number of its <c>verify.recorded</c>.</param>
/// <param name="Results">Its certified results, when it is a failed test run that proved them (schema 7, plan revision 60).</param>
/// <param name="Strength">What it measured, when it is a strength check (schema 15).</param>
/// <param name="Review">What the review came to, when it is a review (schema 15).</param>
public sealed record ReceiptRow(
    VerificationId ReceiptId,
    SessionId SessionId,
    GoalId? GoalId,
    OperationId OperationId,
    string VerifierId,
    VerifierKind Kind,
    Sha256Digest VerifierConfigDigest,
    Sha256Digest ArgvDigest,
    int ExitCode,
    VerificationStatus Status,
    Sha256Digest SourceRevisionBefore,
    Sha256Digest SourceRevisionAfter,
    ArtifactId OutputArtifact,
    bool Baseline,
    Seq RecordedSeq,
    TestResults? Results = null,
    StrengthResults? Strength = null,
    ReviewResults? Review = null);
