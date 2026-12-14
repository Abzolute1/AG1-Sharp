using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>The <c>artifacts</c> projection (journal schema 4): stored content under an identifier.</summary>
/// <param name="ArtifactId">The artifact.</param>
/// <param name="SessionId">The session it belongs to.</param>
/// <param name="Kind">What the content is.</param>
/// <param name="Sha256">The digest of the content, under which it is stored.</param>
/// <param name="Bytes">The size of the content.</param>
/// <param name="Tool">The tool the content belongs to.</param>
/// <param name="OperationId">The operation of a result or an output.</param>
/// <param name="TurnId">The turn of a payload.</param>
/// <param name="Selector">The tool call id of a payload, or the name of an output stream.</param>
/// <param name="MessageSeq">The message of the conversation the content belongs to.</param>
/// <param name="FileReference">The file a result shows lines of.</param>
/// <param name="Lines">The lines shown.</param>
/// <param name="RecordedSeq">The sequence number of <c>artifact.recorded</c>.</param>
public sealed record ArtifactRow(
    ArtifactId ArtifactId,
    SessionId SessionId,
    ArtifactKind Kind,
    Sha256Digest Sha256,
    long Bytes,
    string Tool,
    OperationId? OperationId,
    TurnId? TurnId,
    string? Selector,
    long? MessageSeq,
    string? FileReference,
    string? Lines,
    Seq RecordedSeq);
