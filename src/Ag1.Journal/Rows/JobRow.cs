using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>jobs</c> projection: one background job (P4.4 contract 15, schema 6).</summary>
/// <param name="JobId">The job.</param>
/// <param name="SessionId">The session that started it.</param>
/// <param name="OperationId">The <c>job</c> operation that started it.</param>
/// <param name="CommandDigest">The binding of its command (plan revision 30).</param>
/// <param name="State">Where it stands.</param>
/// <param name="Pid">Its process id, once running.</param>
/// <param name="ExitCode">Its exit code, once exited.</param>
/// <param name="OutputArtifact">The tail of its output, once exited.</param>
/// <param name="Epoch">The writer epoch of its intent.</param>
/// <param name="IntentUtc">The stamped time of its intent.</param>
/// <param name="IntentSeq">The sequence number of its <c>job.intent</c>.</param>
/// <param name="ClosedSeq">The sequence number of its <c>job.exited</c> or <c>job.unknown</c>.</param>
public sealed record JobRow(
    JobId JobId,
    SessionId SessionId,
    OperationId OperationId,
    Sha256Digest CommandDigest,
    JobState State,
    int? Pid,
    int? ExitCode,
    ArtifactId? OutputArtifact,
    Epoch Epoch,
    DateTimeOffset IntentUtc,
    Seq IntentSeq,
    Seq? ClosedSeq);
