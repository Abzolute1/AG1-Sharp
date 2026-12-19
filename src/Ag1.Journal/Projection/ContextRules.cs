using Ag1.Contracts.Events;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The projection rules of context virtualization (journal schema 4, design spec §7.12, P4.4 contract 20).
/// They make its durable invariants properties of the journal itself: the messages of a conversation are
/// recorded without a gap and nothing is reduced that is not recorded (CV-8); a message's rung only increases
/// within one configuration key and no ledger entry is rewritten (CV-6); an artifact belongs to the session
/// that recorded it; a reduction or a rebase is accepted only in the batch of the request it was made for,
/// before that request can be recorded as sent; a request that names its parts is compiled only from a
/// recorded conversation; and a replay boundary stands exactly where recording begins.
/// </summary>
internal static class ContextRules
{
    private const int MaxToolLength = 128;
    private const int MaxSelectorLength = 256;
    private const int MaxReferenceLength = 1_024;
    /// <summary>
    /// The most markers one request names (audit 2026-12-02, V16): one summary, one custody marker, and a catalog marker for each stretch of
    /// pruned rounds. A stretch is at least one round, so there are never more than the messages; this bounds what one event may carry.
    /// </summary>
    private const int MaxMarkers = 4_096;

    public static void Record(ArtifactRecorded recorded, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (session.State == SessionState.Closed)
        {
            throw Reject.Precondition($"Session {session.SessionId} is closed.");
        }

        if (tables.Artifacts.Find(recorded.ArtifactId) is not null)
        {
            throw Reject.AlreadyExists($"Artifact {recorded.ArtifactId}");
        }

        if (recorded.Bytes < 0 || !IsLabel(recorded.Tool, MaxToolLength) || !IsOptionalLabel(recorded.FileReference, MaxReferenceLength) || !IsOptionalLabel(recorded.Lines, MaxToolLength))
        {
            throw Reject.InvalidPayload("An artifact has a size, names the tool its content belongs to, and names a file in one line.");
        }

        switch (recorded)
        {
            case { Kind: ArtifactKind.Result, OperationId: { } operation, TurnId: null, Selector: null, MessageSeq: >= 1 }:
                if (OperationRules.Load(operation, session, tables).ResultDigest is null)
                {
                    throw Reject.Precondition($"Operation {operation} has not settled; it has no result yet.");
                }

                if (tables.Artifacts.FindResult(operation) is { } existing)
                {
                    throw Reject.AlreadyExists($"The result of operation {operation} (artifact {existing.ArtifactId})");
                }

                break;
            case { Kind: ArtifactKind.Output, OperationId: { } operation, TurnId: null, Selector: { } stream, MessageSeq: null, FileReference: null, Lines: null } when IsLabel(stream, MaxToolLength):
                if (OperationRules.Load(operation, session, tables).ResultDigest is null)
                {
                    throw Reject.Precondition($"Operation {operation} has not settled; it has no output yet.");
                }

                break;
            case { Kind: ArtifactKind.Payload, OperationId: null, TurnId: { } turn, Selector: { } call, MessageSeq: >= 1, FileReference: null, Lines: null } when IsLabel(call, MaxSelectorLength):
                if (tables.Turns.Find(turn)?.SessionId != session.SessionId)
                {
                    throw Reject.NotFound($"Turn {turn} of session {session.SessionId}");
                }

                break;
            default:
                throw Reject.InvalidPayload("A result artifact names its operation and message; an output its operation and stream; a payload its turn, tool call and message.");
        }

        tables.Artifacts.Insert(new ArtifactRow(
            recorded.ArtifactId,
            session.SessionId,
            recorded.Kind,
            recorded.Sha256,
            recorded.Bytes,
            recorded.Tool,
            recorded.OperationId,
            recorded.TurnId,
            recorded.Selector,
            recorded.MessageSeq,
            recorded.FileReference,
            recorded.Lines,
            context.Seq));
    }

    /// <summary>
    /// The boundary of replay in a session that made requests before its conversation was recorded. It stands
    /// once, where the recording begins: the conversation is recorded in the same batch, from its first message.
    /// </summary>
    public static void Migrate(ContextMigrated migrated, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRules.LoadOpenTurn(migrated.TurnId, session, tables);
        if (migrated.Requests <= 0)
        {
            throw Reject.InvalidPayload("A replay boundary says how many requests were made before it; a session that made none has no boundary.");
        }

        if (session.ContextMessages != 0)
        {
            throw Reject.Precondition($"The conversation of session {session.SessionId} is already recorded; its replay boundary cannot be set now.");
        }

        context.Batch.MigrationBegan(migrated.TurnId);
    }

    /// <summary>
    /// The calibration factor changes (P5.4 contract 10; plan revision 65, design notes C4): in
    /// the batch of the compile that uses it, so the turn is about to compile exactly that request; the factor is within
    /// contract 10's clamp. The rows do not change; the factor is the Kernel's.
    /// </summary>
    public static void Calibrate(ContextCalibrated calibrated, SessionRow session, JournalTables tables)
    {
        TurnRules.LoadCompiling(calibrated.TurnId, calibrated.Request, session, tables);
        if (calibrated.FactorTenThousandths is < ContextCalibrated.MinFactor or > ContextCalibrated.MaxFactor)
        {
            throw Reject.InvalidPayload($"A calibration factor is {ContextCalibrated.MinFactor} to {ContextCalibrated.MaxFactor} ten-thousandths.");
        }
    }

    /// <summary>
    /// The calibration is seeded (P5.4 contract 10; plan revision 65, C4): before the turn compiles its first request, with
    /// two counts above 0. That it is the session's only seed is the Kernel's rule. The rows do not change.
    /// </summary>
    public static void Seed(ContextCalibrationSeeded seeded, SessionRow session, JournalTables tables)
    {
        TurnRules.LoadCompiling(seeded.TurnId, 1, session, tables);
        if (seeded.ExactTokens <= 0 || seeded.EstimatedTokens <= 0)
        {
            throw Reject.InvalidPayload("A calibration seed has an exact count and an estimate, both above 0.");
        }
    }

    /// <summary>Messages join the conversation: their positions continue it without a gap.</summary>
    public static SessionRow Append(ContextRecorded recorded, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRow turn = TurnRules.LoadOpenTurn(recorded.TurnId, session, tables);
        if (recorded.SteeredAfter is { } after &&
            (after <= 0 || recorded.Messages.Count != 1 || turn.Requests != after || turn.PendingRequest is not null))
        {
            throw Reject.Precondition("A mid-turn owner update is one message after the latest answered request, before the next is compiled.");
        }

        if (recorded.Messages.Count is 0 or > ContextRecorded.MaxEntries)
        {
            throw Reject.InvalidPayload($"A context.recorded event carries 1 to {ContextRecorded.MaxEntries} messages.");
        }

        long next = session.ContextMessages;
        foreach (RecordedMessage message in recorded.Messages)
        {
            if (message.Bytes <= 0)
            {
                throw Reject.InvalidPayload("A recorded message has a size.");
            }

            if (message.MessageSeq != ++next)
            {
                throw Reject.Precondition($"The conversation of session {session.SessionId} holds {next - 1} messages; the next is recorded as message {next}, not {message.MessageSeq}.");
            }
        }

        context.Batch.MessagesRecorded(recorded.TurnId);
        return session with { ContextMessages = next };
    }

    public static void Reduce(ContextReduced reduced, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRules.LoadCompiling(reduced.TurnId, reduced.Request, session, tables);
        if (reduced.Entries.Count is 0 or > ContextReduced.MaxEntries)
        {
            throw Reject.InvalidPayload($"A context.reduced event carries 1 to {ContextReduced.MaxEntries} entries.");
        }

        long previous = 0;
        foreach (ReducedMessage entry in reduced.Entries)
        {
            // R7 is not a reduction of single messages: only the activation of a summary records it.
            if (entry.MessageSeq <= previous || entry.Rung is < Rung.ResultStub or > Rung.SegmentArchived)
            {
                throw Reject.InvalidPayload("The entries of a reduction name messages in ascending order, each at a rung from R1 to R6.");
            }

            previous = entry.MessageSeq;
            if (entry.MessageSeq > session.ContextMessages)
            {
                throw Reject.Precondition($"Message {entry.MessageSeq} of session {session.SessionId} is not recorded; only a recorded message can be reduced.");
            }

            Rung current = tables.Ledger.CurrentRung(session.SessionId, entry.MessageSeq, session.LedgerSeq);
            if (entry.Rung <= current)
            {
                throw Reject.Precondition($"Message {entry.MessageSeq} of session {session.SessionId} is at rung {current}; a rung never decreases.");
            }

            if (entry.ArtifactId is { } artifact && tables.Artifacts.Find(artifact)?.SessionId != session.SessionId)
            {
                throw Reject.NotFound($"Artifact {artifact} of session {session.SessionId}");
            }

            tables.Ledger.Insert(new LedgerRow(session.SessionId, entry.MessageSeq, context.Seq, entry.Rung, entry.StubDigest, entry.ArtifactId));
        }

        context.Batch.ContextChanged(reduced.TurnId, reduced.Request);
    }

    public static SessionRow Rebase(ContextRebased rebased, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRules.LoadCompiling(rebased.TurnId, rebased.Request, session, tables);
        bool rekeyed = rebased.Reason is RebaseReason.ConfigurationChanged or RebaseReason.Resumed;
        if (rebased.Reason == RebaseReason.None
            || rebased.FirstChangedIndex < 0
            || rebased.TokensBefore < 0
            || rebased.TokensAfter < 0
            || rekeyed != rebased.Key is not null)
        {
            throw Reject.InvalidPayload("A rebase has a reason and counts, and names the new configuration key exactly when a changed key is the reason.");
        }

        // A compaction's rebase is journaled with its activation, which is a batch of its own, after the activation; the compile it
        // was made for follows in the next batch (audit 2026-12-02, V2). Every other rebase stands in the batch of its compile.
        if (rebased.Reason == RebaseReason.CompactionActivated && context.Batch.CompactionActivated)
        {
            return session;
        }

        context.Batch.ContextChanged(rebased.TurnId, rebased.Request);
        if (rebased.Key is not { } key)
        {
            return session;
        }

        if (session.ContextKey == key)
        {
            throw Reject.Precondition($"Session {session.SessionId} is already compiled under that configuration key.");
        }

        // The ledger starts again: only entries after this event count from here on.
        return session with { ContextKey = key, LedgerSeq = context.Seq };
    }

    /// <summary>
    /// Applies what a compiled request says about itself: it was compiled under the session's key, and it names
    /// every part of the request besides the conversation by the digest it is stored under.
    /// </summary>
    public static SessionRow Report(ContextCompiled compiled, SessionRow session)
    {
        if (compiled.Compile is not { } report || compiled.Parts is not { } parts)
        {
            if (compiled.Compile is not null || compiled.Parts is not null)
            {
                throw Reject.InvalidPayload("A compiled request carries its statistics and its parts together, or neither.");
            }

            // A request without parts is one of a session whose conversation was never recorded (journal schema 3).
            return session.ContextMessages == 0
                ? session
                : throw Reject.Precondition($"The conversation of session {session.SessionId} is recorded; a request compiled from it names its parts.");
        }

        RungCounts at = report.AtRung;
        long[] counts =
        [
            report.TokensBefore, report.TokensAfter, report.Target, report.LowWater, report.FixedTokens, report.ProtectedMessages,
            report.LeasedTokens, report.ResidentStubTokens, report.Headroom, report.OverTargetTokens, report.UnchangedPrefix,
            at.ResultStub, at.PayloadStub, at.ThinkingDropped, at.MetadataEvicted, at.RoundPruned, at.SegmentArchived, at.Summarised,
        ];
        if (Array.Exists(counts, static count => count < 0))
        {
            throw Reject.InvalidPayload("The statistics of a compile cannot be negative.");
        }

        if (parts.MaxOutputTokens <= 0
            || !Enum.IsDefined(parts.Effort)
            || parts.Markers.Count > MaxMarkers
            || parts.Markers.Any(marker => marker.KeptSkills is not null
                && marker != parts.Markers.LastOrDefault(static item => item.Kind is MarkerKind.Custody or MarkerKind.Summary))
            || parts.Markers.Count(static marker => marker.Kind == MarkerKind.Summary) > 1
            || parts.Markers.Count(static marker => marker.Kind == MarkerKind.Custody) > 1
            || parts.Markers.Where(static marker => marker.Kind == MarkerKind.Catalog).Select(static marker => marker.BeforeSeq).Distinct().Count() != parts.Markers.Count(static marker => marker.Kind == MarkerKind.Catalog)
            || parts.Markers.Any(marker => marker.Kind == MarkerKind.None || !Enum.IsDefined(marker.Kind) || marker.BeforeSeq < 1 || marker.BeforeSeq > session.ContextMessages || !IsLabel(marker.State, MaxReferenceLength)))
        {
            throw Reject.InvalidPayload("The parts of a request are an output limit, an effort, and before recorded messages at most one summary, one custody marker and one catalog marker for each pruned stretch.");
        }

        if (parts.Instructions is { } instructions && (!IsLabel(instructions.File, MaxReferenceLength) || instructions.Bytes <= 0))
        {
            throw Reject.InvalidPayload("The project's instructions of a request name the file they were read from and its size.");
        }

        if (session.ContextMessages == 0)
        {
            throw Reject.Precondition($"Nothing of the conversation of session {session.SessionId} is recorded; a request is compiled only from recorded messages.");
        }

        if (session.ContextKey is { } key && key != report.Key)
        {
            throw Reject.Precondition($"Session {session.SessionId} is compiled under another configuration key; a changed key is recorded as context.rebased first.");
        }

        return session with { ContextKey = report.Key };
    }

    private static bool IsLabel(string text, int maxLength) =>
        text.Length > 0 && text.Length <= maxLength && !text.Any(char.IsControl);

    private static bool IsOptionalLabel(string? text, int maxLength) => text is null || IsLabel(text, maxLength);
}
